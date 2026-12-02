using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of the batch line stage endpoints (<c>transition</c>, <c>split</c>, <c>correction</c>) over the
/// real HTTP pipeline and an isolated SQL Server database: history appended, snapshot scoping, <c>If-Match</c>
/// conflicts including a true race, waits and Owner overrides, sublot splits, and Owner corrections that keep
/// earlier history (requirements 4.1 to 4.10).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ProductionLineProgressApiTests
{
    private const string Password = "Staff!Member#2025";
    private readonly AcceptanceApiFactory _factory;

    public ProductionLineProgressApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Transition_ValidStage_AppendsHistoryAndReturnsNewETagAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync();

        using HttpResponseMessage response = await PostAsync(
            staff,
            seed.Route("transition"),
            new { targetStageId = seed.Sand, note = "sanded" },
            await seed.ETagAsync(_factory));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await ReadJsonAsync(response);
        Assert.Equal(seed.Sand, body.GetProperty("currentStageId").GetGuid());
        Assert.NotEmpty(body.GetProperty("eTag").GetString()!);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        StageHistory entry = await verify.StageHistories.SingleAsync(history => history.ProductionBatchLineId == seed.LineId);
        Assert.Equal(seed.GlueUp, entry.PriorStageId);
        Assert.Equal(seed.Sand, entry.WorkflowStageId);
        Assert.NotEqual(Guid.Empty, entry.ActorUserId);
        Assert.Equal("sanded", entry.Note);
        Assert.Equal(StageHistoryEntryTypes.Transition, entry.EntryType);
        Assert.Equal(seed.Sand, (await verify.ProductionBatchLines.SingleAsync(line => line.Id == seed.LineId)).CurrentStageId);
    }

    [Fact]
    public async Task Transition_StageOutsideSnapshot_ReturnsBadRequestAndChangesNothingAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync();

        using HttpResponseMessage response = await PostAsync(
            staff,
            seed.Route("transition"),
            new { targetStageId = Guid.NewGuid() },
            await seed.ETagAsync(_factory));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.StageHistories.AnyAsync(history => history.ProductionBatchLineId == seed.LineId));
        Assert.Equal(seed.GlueUp, (await verify.ProductionBatchLines.SingleAsync(line => line.Id == seed.LineId)).CurrentStageId);
    }

    [Fact]
    public async Task Transition_StaleIfMatch_ReturnsPreconditionFailedAndAppendsNothingAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync();
        string original = await seed.ETagAsync(_factory);
        using HttpResponseMessage first = await PostAsync(staff, seed.Route("transition"), new { targetStageId = seed.Sand }, original);

        using HttpResponseMessage stale = await PostAsync(staff, seed.Route("transition"), new { targetStageId = seed.GlueUp }, original);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(1, await verify.StageHistories.CountAsync(history => history.ProductionBatchLineId == seed.LineId));
    }

    [Fact]
    public async Task Transition_TwoRequestsWithSameVersion_ExactlyOneSucceedsAsync()
    {
        using HttpClient first = await NewStaffAsync();
        using HttpClient second = await NewStaffAsync();
        Seed seed = await SeedAsync();
        string version = await seed.ETagAsync(_factory);

        HttpResponseMessage[] responses = await Task.WhenAll(
            PostAsync(first, seed.Route("transition"), new { targetStageId = seed.Sand }, version),
            PostAsync(second, seed.Route("transition"), new { targetStageId = seed.Cure }, version));
        try
        {
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.PreconditionFailed));
            await using PenguinPlankDbContext verify = _factory.CreateContext();
            Assert.Equal(1, await verify.StageHistories.CountAsync(history => history.ProductionBatchLineId == seed.LineId));
        }
        finally
        {
            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task Transition_MissingIfMatch_ReturnsBadRequestAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync();

        using HttpResponseMessage response = await PostAsync(staff, seed.Route("transition"), new { targetStageId = seed.Sand }, ifMatch: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Transition_UnknownLine_ReturnsNotFoundAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync();

        using HttpResponseMessage response = await PostAsync(
            staff,
            $"/api/v1/production-batches/{seed.BatchId}/lines/{Guid.NewGuid()}/transition",
            new { targetStageId = seed.Sand },
            await seed.ETagAsync(_factory));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Transition_WaitActive_StaffAndOwnerWithoutReasonAreRefusedAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Seed seed = await SeedAsync();
        using HttpResponseMessage intoCure = await PostAsync(staff, seed.Route("transition"), new { targetStageId = seed.Cure }, await seed.ETagAsync(_factory));
        JsonElement entered = await ReadJsonAsync(intoCure);
        Assert.NotNull(entered.GetProperty("waitUntilUtc").GetString());

        using HttpResponseMessage asStaff = await PostAsync(
            staff,
            seed.Route("transition"),
            new { targetStageId = seed.Sand, waitOverrideReason = "hurry" },
            await seed.ETagAsync(_factory));
        using HttpResponseMessage ownerNoReason = await PostAsync(
            owner,
            seed.Route("transition"),
            new { targetStageId = seed.Sand },
            await seed.ETagAsync(_factory));

        Assert.Equal(HttpStatusCode.Conflict, asStaff.StatusCode);
        Assert.Contains("WaitPeriodActive", await asStaff.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, ownerNoReason.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(1, await verify.StageHistories.CountAsync(history => history.ProductionBatchLineId == seed.LineId));
    }

    [Fact]
    public async Task Transition_WaitActiveOwnerBlankReason_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Seed seed = await SeedAsync(waitUntil: DateTimeOffset.UtcNow.AddHours(3));

        using HttpResponseMessage response = await PostAsync(
            owner,
            seed.Route("transition"),
            new { targetStageId = seed.Sand, waitOverrideReason = "  " },
            await seed.ETagAsync(_factory));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Transition_WaitActiveOwnerWithReason_ProceedsAndRecordsReasonAndActorAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Seed seed = await SeedAsync(waitUntil: DateTimeOffset.UtcNow.AddHours(3));

        using HttpResponseMessage response = await PostAsync(
            owner,
            seed.Route("transition"),
            new { targetStageId = seed.Sand, waitOverrideReason = "Dry enough" },
            await seed.ETagAsync(_factory));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        StageHistory entry = await verify.StageHistories.SingleAsync(history => history.ProductionBatchLineId == seed.LineId);
        Assert.Equal("Dry enough", entry.Reason);
        Assert.NotEqual(Guid.Empty, entry.ActorUserId);
        Assert.Null((await verify.ProductionBatchLines.SingleAsync(line => line.Id == seed.LineId)).WaitUntilUtc);
    }

    [Fact]
    public async Task Split_QuantitiesSumToParent_CreatesSublotsWithParentLinkAndStageAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(quantity: 10);

        using HttpResponseMessage response = await PostAsync(staff, seed.Route("split"), Quantities(4, 6), await seed.ETagAsync(_factory));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        List<ProductionBatchLine> sublots = await verify.ProductionBatchLines
            .Where(line => line.ParentBatchLineId == seed.LineId)
            .OrderBy(line => line.PlannedQuantity)
            .ToListAsync();
        Assert.Equal([4, 6], sublots.Select(sublot => sublot.PlannedQuantity));
        Assert.All(sublots, sublot =>
        {
            Assert.Equal(seed.GlueUp, sublot.CurrentStageId);
            Assert.Equal(seed.BatchId, sublot.ProductionBatchId);
            Assert.Equal(seed.VariantId, sublot.VariantId);
        });
        ProductionBatchLine parent = await verify.ProductionBatchLines.SingleAsync(line => line.Id == seed.LineId);
        Assert.Equal(10, parent.PlannedQuantity);
        Assert.Equal(seed.GlueUp, parent.CurrentStageId);
    }

    [Fact]
    public async Task Split_SublotsProgressIndependentlyAndParentQuantityStaysAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(quantity: 10);
        using HttpResponseMessage split = await PostAsync(staff, seed.Route("split"), Quantities(4, 6), await seed.ETagAsync(_factory));
        JsonElement sublots = (await ReadJsonAsync(split)).GetProperty("sublots");
        JsonElement first = sublots[0];

        using HttpResponseMessage moved = await PostAsync(
            staff,
            $"/api/v1/production-batches/{seed.BatchId}/lines/{first.GetProperty("lineId").GetGuid()}/transition",
            new { targetStageId = seed.Sand },
            first.GetProperty("eTag").GetString());

        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(10, (await verify.ProductionBatchLines.SingleAsync(line => line.Id == seed.LineId)).PlannedQuantity);
        List<Guid?> sublotStages = await verify.ProductionBatchLines
            .Where(line => line.ParentBatchLineId == seed.LineId)
            .Select(line => line.CurrentStageId)
            .ToListAsync();
        Assert.Contains<Guid?>(seed.GlueUp, sublotStages);
        Assert.Contains<Guid?>(seed.Sand, sublotStages);
    }

    [Fact]
    public async Task Split_QuantitiesDoNotSum_ReturnsBadRequestAndChangesNothingAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(quantity: 10);

        using HttpResponseMessage response = await PostAsync(staff, seed.Route("split"), Quantities(4, 5), await seed.ETagAsync(_factory));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.ProductionBatchLines.AnyAsync(line => line.ParentBatchLineId == seed.LineId));
        Assert.Equal(
            BatchCreationPolicy.InitialLineDisposition,
            (await verify.ProductionBatchLines.SingleAsync(line => line.Id == seed.LineId)).Disposition);
    }

    [Fact]
    public async Task Split_StaleIfMatch_ReturnsPreconditionFailedAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(quantity: 10);
        string original = await seed.ETagAsync(_factory);
        using HttpResponseMessage moved = await PostAsync(staff, seed.Route("transition"), new { targetStageId = seed.Sand }, original);

        using HttpResponseMessage response = await PostAsync(staff, seed.Route("split"), Quantities(10), original);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
    }

    [Fact]
    public async Task Correction_AsStaff_ReturnsForbiddenAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync();

        using HttpResponseMessage response = await PostAsync(
            staff,
            seed.Route("correction"),
            new { targetStageId = seed.Sand, reason = "typo" },
            await seed.ETagAsync(_factory));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Correction_BlankReason_ReturnsBadRequestAsync(string? reason)
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Seed seed = await SeedAsync();

        using HttpResponseMessage response = await PostAsync(
            owner,
            seed.Route("correction"),
            new { targetStageId = seed.Sand, reason },
            await seed.ETagAsync(_factory));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.StageHistories.AnyAsync(history => history.ProductionBatchLineId == seed.LineId));
    }

    [Fact]
    public async Task Correction_AsOwner_AppendsCorrectionAndPreservesPriorHistoryAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Seed seed = await SeedAsync();
        using HttpResponseMessage moved = await PostAsync(owner, seed.Route("transition"), new { targetStageId = seed.Sand }, await seed.ETagAsync(_factory));
        await using PenguinPlankDbContext before = _factory.CreateContext();
        StageHistory original = await before.StageHistories.AsNoTracking().SingleAsync(history => history.ProductionBatchLineId == seed.LineId);

        using HttpResponseMessage response = await PostAsync(
            owner,
            seed.Route("correction"),
            new { targetStageId = seed.GlueUp, reason = "Moved by mistake" },
            await seed.ETagAsync(_factory));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        List<StageHistory> entries = await verify.StageHistories
            .AsNoTracking()
            .Where(history => history.ProductionBatchLineId == seed.LineId)
            .OrderBy(history => history.EnteredAtUtc)
            .ToListAsync();
        Assert.Equal(2, entries.Count);
        Assert.Equal(original.Id, entries[0].Id);
        Assert.Equal(original.WorkflowStageId, entries[0].WorkflowStageId);
        Assert.Equal(original.PriorStageId, entries[0].PriorStageId);
        Assert.Equal(original.EnteredAtUtc, entries[0].EnteredAtUtc);
        Assert.Equal(original.ActorUserId, entries[0].ActorUserId);
        Assert.Equal(StageHistoryEntryTypes.Correction, entries[1].EntryType);
        Assert.Equal("Moved by mistake", entries[1].Reason);
        Assert.Equal(seed.Sand, entries[1].PriorStageId);
        Assert.Equal(seed.GlueUp, entries[1].WorkflowStageId);
        Assert.Equal(seed.GlueUp, (await verify.ProductionBatchLines.SingleAsync(line => line.Id == seed.LineId)).CurrentStageId);
    }

    [Fact]
    public async Task Transition_Unauthenticated_ReturnsUnauthorizedAsync()
    {
        using HttpClient anonymous = _factory.CreateClient();

        using HttpResponseMessage response = await anonymous.PostAsJsonAsync(
            $"/api/v1/production-batches/{Guid.NewGuid()}/lines/{Guid.NewGuid()}/transition",
            new { });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string route, object body, string? ifMatch)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, route) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private static object Quantities(params int[] quantities) => new { quantities };

    private Task<HttpClient> NewStaffAsync() =>
        AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);

    private async Task<Seed> SeedAsync(int quantity = 5, DateTimeOffset? waitUntil = null)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Boards-{Guid.NewGuid():N}", ActiveFlag = true };
        WorkflowStage[] stages =
        [
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Cure", SequenceOrder = 1, ExpectedWaitHours = 24 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 2 },
        ];
        var snapshot = WorkflowSnapshotPolicy.Capture(workflow, stages);
        var batch = new ProductionBatch
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflow.Id,
            VariantId = Guid.NewGuid(),
            PlannedQuantity = quantity,
            Status = BatchCreationPolicy.InitialBatchStatus,
            WorkflowSnapshot = WorkflowSnapshotJson.Serialize(snapshot),
        };
        var line = new ProductionBatchLine
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batch.Id,
            VariantId = batch.VariantId,
            PlannedQuantity = quantity,
            CurrentStageId = stages[0].Id,
            Disposition = BatchCreationPolicy.InitialLineDisposition,
            WaitUntilUtc = waitUntil,
        };
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(stages);
        context.ProductionBatches.Add(batch);
        context.ProductionBatchLines.Add(line);
        await context.SaveChangesAsync();
        return new Seed(batch.Id, line.Id, batch.VariantId, stages[0].Id, stages[1].Id, stages[2].Id);
    }

    private sealed record Seed(Guid BatchId, Guid LineId, Guid VariantId, Guid GlueUp, Guid Cure, Guid Sand)
    {
        public string Route(string action) => $"/api/v1/production-batches/{BatchId}/lines/{LineId}/{action}";

        public async Task<string> ETagAsync(AcceptanceApiFactory factory)
        {
            await using PenguinPlankDbContext context = factory.CreateContext();
            byte[] rowVersion = await context.ProductionBatchLines
                .AsNoTracking()
                .Where(line => line.Id == LineId)
                .Select(line => line.RowVersion)
                .SingleAsync();
            return ETag.Encode(rowVersion);
        }
    }
}
