using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of <c>POST /api/v1/production-batches/{id}/complete</c> over the real HTTP pipeline and an
/// isolated SQL Server database: pieces and the Workshop receipt, rework and scrap in the completed record, retry
/// replay, refusal of a second key, a true race between two keys, and the request checks (requirements 5.1 to
/// 5.14).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ProductionBatchCompletionApiTests
{
    private const string Password = "Staff!Member#2025";
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;

    private readonly AcceptanceApiFactory _factory;

    public ProductionBatchCompletionApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Complete_MixedOutput_CreatesPiecesReceivesAcceptedAndReportsReworkAndScrapAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(TrackingMode.Serialized, 10);

        using HttpResponseMessage response = await PostAsync(
            staff,
            seed,
            new
            {
                lines = new[]
                {
                    new
                    {
                        lineId = seed.LineId,
                        accepted = 6,
                        rework = 3,
                        scrap = 1,
                        reworkStageId = (Guid?)seed.Sand,
                        scrapReason = "Knot split",
                    },
                },
            },
            NewKey());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await ReadJsonAsync(response);
        Assert.Equal(6, body.GetProperty("acceptedQuantity").GetInt32());
        Assert.Equal(3, body.GetProperty("reworkQuantity").GetInt32());
        Assert.Equal(1, body.GetProperty("scrapQuantity").GetInt32());
        JsonElement line = body.GetProperty("lines")[0];
        Assert.Equal(3, line.GetProperty("reworkQuantity").GetInt32());
        Assert.Equal("Knot split", line.GetProperty("scrapReason").GetString());
        Assert.NotEmpty(response.Headers.ETag!.Tag);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(6, await verify.ProductPieces.CountAsync(piece => piece.VariantId == seed.VariantId));
        Assert.Equal(
            6,
            await verify.InventoryBalances
                .Where(balance => balance.VariantId == seed.VariantId && balance.LocationId == s_workshop)
                .Select(balance => balance.Quantity)
                .SingleAsync());
        Assert.Equal(BatchCompletionPolicy.CompletedBatchStatus, (await verify.ProductionBatches.SingleAsync(b => b.Id == seed.BatchId)).Status);
        Assert.Equal(1, await verify.StageHistories.CountAsync(history => history.ProductionBatchLineId == seed.LineId));
    }

    [Fact]
    public async Task Complete_RetryWithSameKey_ReturnsSameBodyAndCreatesNothingTwiceAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(TrackingMode.Serialized, 3);
        string key = NewKey();
        object body = AcceptAll(seed, 3);

        using HttpResponseMessage first = await PostAsync(staff, seed, body, key);
        using HttpResponseMessage retry = await PostAsync(staff, seed, body, key);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await retry.Content.ReadAsStringAsync());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(3, await verify.ProductPieces.CountAsync(piece => piece.VariantId == seed.VariantId));
        Assert.Equal(3, await verify.InventoryMovementLines.CountAsync(line => line.VariantId == seed.VariantId));
    }

    [Fact]
    public async Task Complete_SameKeyChangedBody_ReturnsConflictAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(TrackingMode.Quantity, 4);
        string key = NewKey();
        using HttpResponseMessage first = await PostAsync(staff, seed, AcceptAll(seed, 4), key);

        using HttpResponseMessage conflict = await PostAsync(
            staff,
            seed,
            new { lines = new[] { new { lineId = seed.LineId, accepted = 3, scrap = 1, scrapReason = "x" } } },
            key);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("IdempotencyConflict", await conflict.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Complete_SecondKeyAfterCompletion_ReturnsBatchAlreadyCompletedAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(TrackingMode.Serialized, 2);
        using HttpResponseMessage first = await PostAsync(staff, seed, AcceptAll(seed, 2), NewKey());

        using HttpResponseMessage second = await PostAsync(staff, seed, AcceptAll(seed, 2), NewKey());

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("BatchAlreadyCompleted", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(2, await verify.ProductPieces.CountAsync(piece => piece.VariantId == seed.VariantId));
    }

    [Fact]
    public async Task Complete_TwoKeysAtOnce_ExactlyOneSucceedsAndStockIsCreatedOnceAsync()
    {
        using HttpClient first = await NewStaffAsync();
        using HttpClient second = await NewStaffAsync();
        Seed seed = await SeedAsync(TrackingMode.Serialized, 4);
        object body = AcceptAll(seed, 4);

        HttpResponseMessage[] responses = await Task.WhenAll(
            PostAsync(first, seed, body, NewKey()),
            PostAsync(second, seed, body, NewKey()));
        try
        {
            string diagnostics = string.Join(" | ", await Task.WhenAll(responses.Select(async r => $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}")));
            Assert.True(responses.Count(response => response.StatusCode == HttpStatusCode.OK) == 1, diagnostics);
            Assert.True(responses.Count(response => response.StatusCode == HttpStatusCode.Conflict) == 1, diagnostics);
            await using PenguinPlankDbContext verify = _factory.CreateContext();
            Assert.Equal(4, await verify.ProductPieces.CountAsync(piece => piece.VariantId == seed.VariantId));
            Assert.Equal(
                4,
                await verify.InventoryBalances
                    .Where(balance => balance.VariantId == seed.VariantId && balance.LocationId == s_workshop)
                    .Select(balance => balance.Quantity)
                    .SingleAsync());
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
    public async Task Complete_DispositionsDoNotSum_ReturnsBadRequestAndChangesNothingAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(TrackingMode.Serialized, 5);

        using HttpResponseMessage response = await PostAsync(staff, seed, AcceptAll(seed, 4), NewKey());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("DispositionIncomplete", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.ProductPieces.AnyAsync(piece => piece.VariantId == seed.VariantId));
        Assert.Null((await verify.ProductionBatches.SingleAsync(batch => batch.Id == seed.BatchId)).IdempotencyCompletionToken);
    }

    [Fact]
    public async Task Complete_MissingIdempotencyKey_ReturnsBadRequestAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(TrackingMode.Quantity, 2);

        using HttpResponseMessage response = await PostAsync(staff, seed, AcceptAll(seed, 2), idempotencyKey: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Complete_UnknownBatch_ReturnsNotFoundAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        Seed seed = await SeedAsync(TrackingMode.Quantity, 2);
        Seed unknown = seed with { BatchId = Guid.NewGuid() };

        using HttpResponseMessage response = await PostAsync(staff, unknown, AcceptAll(seed, 2), NewKey());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Complete_Unauthenticated_ReturnsUnauthorizedAsync()
    {
        using HttpClient anonymous = _factory.CreateClient();

        using HttpResponseMessage response = await anonymous.PostAsJsonAsync(
            $"/api/v1/production-batches/{Guid.NewGuid()}/complete",
            new { });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static string NewKey() => Guid.NewGuid().ToString();

    private static object AcceptAll(Seed seed, int quantity) =>
        new { lines = new[] { new { lineId = seed.LineId, accepted = quantity } } };

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, Seed seed, object body, string? idempotencyKey)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, seed.Route) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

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

    private async Task<Seed> SeedAsync(TrackingMode mode, int quantity)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Boards-{Guid.NewGuid():N}", ActiveFlag = true };
        WorkflowStage[] stages =
        [
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 1 },
        ];
        var product = new Product { Id = Guid.NewGuid(), Name = "Board", PublicationState = PublicationState.Draft, ActiveFlag = true };
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"SKU-{Guid.NewGuid():N}",
            TrackingMode = mode,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        };
        var batch = new ProductionBatch
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflow.Id,
            VariantId = variant.Id,
            PlannedQuantity = quantity,
            Status = BatchCreationPolicy.InitialBatchStatus,
            WorkflowSnapshot = WorkflowSnapshotJson.Serialize(WorkflowSnapshotPolicy.Capture(workflow, stages)),
        };
        var line = new ProductionBatchLine
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batch.Id,
            VariantId = variant.Id,
            PlannedQuantity = quantity,
            CurrentStageId = stages[0].Id,
            Disposition = BatchCreationPolicy.InitialLineDisposition,
        };
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(stages);
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        context.ProductionBatches.Add(batch);
        context.ProductionBatchLines.Add(line);
        await context.SaveChangesAsync();
        return new Seed(batch.Id, line.Id, variant.Id, stages[1].Id);
    }

    private sealed record Seed(Guid BatchId, Guid LineId, Guid VariantId, Guid Sand)
    {
        public string Route => $"/api/v1/production-batches/{BatchId}/complete";
    }
}
