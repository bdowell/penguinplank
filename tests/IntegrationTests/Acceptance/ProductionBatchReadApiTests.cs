using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of the production batch reads over the real HTTP pipeline and an isolated SQL Server
/// database: the filtered, sorted and paged list with a total count, the batch detail with its sublots, rework
/// and scrap, the per-line StageHistory in chronological order, the 404 and 400 paths, and the absence of cost
/// fields for Staff (requirements 3.9, 4.12, 5.14, 15.1, 15.2, 15.7).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ProductionBatchReadApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string Route = "/api/v1/production-batches";
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);

    private readonly AcceptanceApiFactory _factory;

    public ProductionBatchReadApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task List_AsStaffWithFilters_ReturnsMatchesAndTotalCountWithoutCostAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        string tag = NewTag();
        Guid variantOne = Guid.NewGuid();
        Guid variantTwo = Guid.NewGuid();
        Guid first = (await SeedAsync(tag, 1, new DateOnly(2026, 9, 10), variantOne)).BatchId;
        Guid second = (await SeedAsync(tag, 2, new DateOnly(2026, 9, 20), variantTwo)).BatchId;
        await SeedAsync(tag, 3, new DateOnly(2026, 9, 30), variantOne);

        JsonElement byPriority = await GetJsonAsync(staff, $"{Route}?status={tag}&priority=2");
        JsonElement byRange = await GetJsonAsync(staff, $"{Route}?status={tag}&targetFrom=2026-09-10&targetTo=2026-09-10");
        JsonElement byVariant = await GetJsonAsync(staff, $"{Route}?status={tag}&variantId={variantTwo}");
        using HttpResponseMessage raw = await staff.GetAsync($"{Route}?status={tag}");

        Assert.Equal(second, SingleItemId(byPriority));
        Assert.Equal(first, SingleItemId(byRange));
        Assert.Equal(second, SingleItemId(byVariant));
        Assert.Equal(HttpStatusCode.OK, raw.StatusCode);
        string body = await raw.Content.ReadAsStringAsync();
        Assert.Contains("\"totalCount\":3", body, StringComparison.Ordinal);
        Assert.DoesNotContain("cost", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("margin", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task List_SortedAndPaged_ReturnsPageWithTotalCountAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        string tag = NewTag();
        await SeedAsync(tag, 1, new DateOnly(2026, 10, 1), Guid.NewGuid());
        Guid high = (await SeedAsync(tag, 9, new DateOnly(2026, 10, 2), Guid.NewGuid())).BatchId;
        await SeedAsync(tag, 5, new DateOnly(2026, 10, 3), Guid.NewGuid());

        JsonElement page = await GetJsonAsync(staff, $"{Route}?status={tag}&sort=priority&desc=true&page=1&pageSize=2");
        JsonElement oversized = await GetJsonAsync(staff, $"{Route}?status={tag}&pageSize=5000");

        Assert.Equal(2, page.GetProperty("items").GetArrayLength());
        Assert.Equal(high, page.GetProperty("items")[0].GetProperty("batchId").GetGuid());
        Assert.Equal(3, page.GetProperty("totalCount").GetInt64());
        Assert.Equal(2, page.GetProperty("pageSize").GetInt32());
        Assert.Equal(200, oversized.GetProperty("pageSize").GetInt32());
    }

    [Theory]
    [InlineData("sort=cost")]
    [InlineData("targetFrom=2026-02-02&targetTo=2026-02-01")]
    public async Task List_InvalidQuery_ReturnsBadRequestAsync(string query)
    {
        using HttpClient staff = await NewStaffAsync();

        using HttpResponseMessage response = await staff.GetAsync($"{Route}?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Get_Unauthenticated_ReturnsUnauthorizedAsync()
    {
        using HttpClient anonymous = _factory.CreateClient();

        using HttpResponseMessage list = await anonymous.GetAsync(Route);
        using HttpResponseMessage detail = await anonymous.GetAsync($"{Route}/{Guid.NewGuid()}");
        using HttpResponseMessage history = await anonymous.GetAsync($"{Route}/{Guid.NewGuid()}/lines/{Guid.NewGuid()}/history");

        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, detail.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, history.StatusCode);
    }

    [Fact]
    public async Task Get_CompletedBatchWithSublot_ReturnsETagHeaderReworkAndScrapAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(NewTag(), 1, new DateOnly(2026, 11, 1), Guid.NewGuid());
        Guid sublotId = await AddCompletedSublotAsync(seed);

        using HttpResponseMessage response = await staff.GetAsync($"{Route}/{seed.BatchId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await ReadJsonAsync(response);
        Assert.Equal(response.Headers.ETag!.Tag, body.GetProperty("eTag").GetString());
        Assert.Equal("2026-11-01", body.GetProperty("targetDate").GetString());
        JsonElement sublot = body.GetProperty("lines").EnumerateArray().Single(line => line.GetProperty("lineId").GetGuid() == sublotId);
        Assert.Equal(seed.LineId, sublot.GetProperty("parentLineId").GetGuid());
        Assert.Equal(3, sublot.GetProperty("reworkQuantity").GetInt32());
        Assert.Equal(1, sublot.GetProperty("scrapQuantity").GetInt32());
        Assert.Equal("Knot split", sublot.GetProperty("scrapReason").GetString());
        Assert.DoesNotContain("cost", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Get_UnknownBatchOrLine_ReturnsNotFoundAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(NewTag(), 1, new DateOnly(2026, 11, 2), Guid.NewGuid());

        using HttpResponseMessage unknownBatch = await staff.GetAsync($"{Route}/{Guid.NewGuid()}");
        using HttpResponseMessage unknownLine = await staff.GetAsync($"{Route}/{seed.BatchId}/lines/{Guid.NewGuid()}/history");

        Assert.Equal(HttpStatusCode.NotFound, unknownBatch.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownLine.StatusCode);
    }

    [Fact]
    public async Task History_AfterTransitionAndCorrection_ReturnsEntriesChronologicallyAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Seed seed = await SeedAsync(NewTag(), 1, new DateOnly(2026, 11, 3), Guid.NewGuid());
        string lineRoute = $"{Route}/{seed.BatchId}/lines/{seed.LineId}";

        using HttpResponseMessage moved = await PostAsync(
            owner,
            $"{lineRoute}/transition",
            new { targetStageId = seed.Sand, note = "sanded" },
            await GetLineETagAsync(owner, seed));
        using HttpResponseMessage corrected = await PostAsync(
            owner,
            $"{lineRoute}/correction",
            new { targetStageId = seed.GlueUp, reason = "Moved by mistake" },
            await GetLineETagAsync(owner, seed));
        JsonElement history = await GetJsonAsync(owner, $"{lineRoute}/history");

        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        JsonElement[] entries = [.. history.EnumerateArray()];
        Assert.Equal(2, entries.Length);
        Assert.Equal("Transition", entries[0].GetProperty("entryType").GetString());
        Assert.Equal("sanded", entries[0].GetProperty("note").GetString());
        Assert.Equal(seed.GlueUp, entries[0].GetProperty("priorStageId").GetGuid());
        Assert.Equal(seed.Sand, entries[0].GetProperty("stageId").GetGuid());
        Assert.Equal("Correction", entries[1].GetProperty("entryType").GetString());
        Assert.Equal("Moved by mistake", entries[1].GetProperty("reason").GetString());
        Assert.True(
            entries[0].GetProperty("enteredAtUtc").GetDateTimeOffset() <= entries[1].GetProperty("enteredAtUtc").GetDateTimeOffset());
    }

    private static string NewTag() => $"T{Guid.NewGuid():N}";

    private static Guid SingleItemId(JsonElement page)
    {
        JsonElement items = page.GetProperty("items");
        Assert.Equal(1, items.GetArrayLength());
        return items[0].GetProperty("batchId").GetGuid();
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string route)
    {
        using HttpResponseMessage response = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static async Task<string> GetLineETagAsync(HttpClient client, Seed seed)
    {
        JsonElement batch = await GetJsonAsync(client, $"{Route}/{seed.BatchId}");
        return batch.GetProperty("lines").EnumerateArray()
            .Single(line => line.GetProperty("lineId").GetGuid() == seed.LineId)
            .GetProperty("eTag").GetString()!;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string route, object body, string ifMatch)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, route) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private Task<HttpClient> NewStaffAsync() =>
        AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);

    private async Task<Guid> AddCompletedSublotAsync(Seed seed)
    {
        Guid sublotId = Guid.NewGuid();
        await using PenguinPlankDbContext context = _factory.CreateContext();
        context.ProductionBatchLines.Add(new ProductionBatchLine
        {
            Id = sublotId,
            ProductionBatchId = seed.BatchId,
            ParentBatchLineId = seed.LineId,
            VariantId = seed.VariantId,
            PlannedQuantity = 10,
            CompletedQuantity = 6,
            ReworkQuantity = 3,
            ScrapQuantity = 1,
            ScrapReason = "Knot split",
            ScrapRecordedByUserId = Guid.NewGuid(),
            ScrapRecordedAtUtc = DateTimeOffset.UtcNow,
            CurrentStageId = seed.Sand,
            Disposition = LineDispositions.Completed,
        });
        await context.SaveChangesAsync();
        return sublotId;
    }

    private async Task<Seed> SeedAsync(string status, int priority, DateOnly target, Guid variantId)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Boards-{Guid.NewGuid():N}", ActiveFlag = true };
        WorkflowStage[] stages =
        [
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 1 },
        ];
        var batch = new ProductionBatch
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflow.Id,
            VariantId = variantId,
            PlannedQuantity = 10,
            Priority = priority,
            Status = status,
            TargetDate = LocalDateConverter.ToStoredValue(target, s_zone),
            WorkflowSnapshot = WorkflowSnapshotJson.Serialize(WorkflowSnapshotPolicy.Capture(workflow, stages)),
        };
        var line = new ProductionBatchLine
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batch.Id,
            VariantId = variantId,
            PlannedQuantity = 10,
            CurrentStageId = stages[0].Id,
            Disposition = BatchCreationPolicy.InitialLineDisposition,
        };
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(stages);
        context.ProductionBatches.Add(batch);
        context.ProductionBatchLines.Add(line);
        await context.SaveChangesAsync();
        return new Seed(batch.Id, line.Id, variantId, stages[0].Id, stages[1].Id);
    }

    private sealed record Seed(Guid BatchId, Guid LineId, Guid VariantId, Guid GlueUp, Guid Sand);
}
