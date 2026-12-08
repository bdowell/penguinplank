using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of <c>POST /api/v1/production-batches</c> over the real HTTP pipeline and an isolated SQL
/// Server database: Owner-only creation, the required idempotency key and CSRF token, replay of a retry, the
/// validation and archived-variant rejections, and the stored snapshot and initial stage (requirements 3.3 to
/// 3.8, 15.4).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ProductionBatchApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string Route = "/api/v1/production-batches";

    private readonly AcceptanceApiFactory _factory;

    public ProductionBatchApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostBatch_ValidBody_CreatesBatchWithSnapshotAndInitialStageAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, Guid firstStageId, Guid variantId) = await SeedAsync(variantActive: true);

        using HttpResponseMessage response = await PostAsync(owner, NewBody(workflowId, variantId, 4), Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Guid batchId = (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
        Assert.Equal($"{Route}/{batchId}", response.Headers.Location!.OriginalString);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        ProductionBatch batch = await verify.ProductionBatches.SingleAsync(candidate => candidate.Id == batchId);
        Assert.Equal(firstStageId, WorkflowSnapshotJson.Deserialize(batch.WorkflowSnapshot!).Stages[0].StageId);
        ProductionBatchLine line = await verify.ProductionBatchLines.SingleAsync(candidate => candidate.ProductionBatchId == batchId);
        Assert.Equal(variantId, line.VariantId);
        Assert.Equal(4, line.PlannedQuantity);
        Assert.Equal(firstStageId, line.CurrentStageId);
        Assert.False(await verify.InventoryBalances.AnyAsync(balance => balance.VariantId == variantId));
    }

    [Fact]
    public async Task PostBatch_WithSourceOrder_StoresOrderAndFiltersListByOrderAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, _, Guid variantId) = await SeedAsync(variantActive: true);
        Guid orderId = Guid.NewGuid();
        object body = new
        {
            workflowId,
            targetDate = TargetDate(7),
            priority = 0,
            lines = new[] { new { variantId, quantity = 3 } },
            sourceOrder = new { channel = "Faire", orderId, orderNumber = " FA-1001 " },
        };
        using HttpResponseMessage unrelated = await PostAsync(owner, NewBody(workflowId, variantId, 1), Guid.NewGuid().ToString());

        using HttpResponseMessage response = await PostAsync(owner, body, Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Created, unrelated.StatusCode);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Guid batchId = (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
        await using (PenguinPlankDbContext verify = _factory.CreateContext())
        {
            ProductionBatch batch = await verify.ProductionBatches.SingleAsync(candidate => candidate.Id == batchId);
            Assert.Equal("Faire", batch.SourceOrderChannel);
            Assert.Equal(orderId, batch.SourceOrderId);
            Assert.Equal("FA-1001", batch.SourceOrderNumber);
        }

        using HttpResponseMessage list = await owner.GetAsync($"{Route}?sourceOrderId={orderId}");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        JsonElement page = await ReadJsonAsync(list);
        JsonElement item = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(batchId, item.GetProperty("batchId").GetGuid());
        using HttpResponseMessage detail = await owner.GetAsync($"{Route}/{batchId}");
        JsonElement source = (await ReadJsonAsync(detail)).GetProperty("sourceOrder");
        Assert.Equal(orderId, source.GetProperty("orderId").GetGuid());
        Assert.Equal("FA-1001", source.GetProperty("orderNumber").GetString());
    }

    [Fact]
    public async Task PostBatch_SameOrderItemTwice_ReturnsConflictAndListsItInProgressAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, _, Guid variantId) = await SeedAsync(variantActive: true);
        Guid orderId = Guid.NewGuid();
        object body = new
        {
            workflowId,
            targetDate = TargetDate(7),
            priority = 0,
            lines = new[] { new { variantId, quantity = 1 } },
            sourceOrder = new { channel = "Faire", orderId, orderNumber = "FA-2002" },
        };

        using HttpResponseMessage first = await PostAsync(owner, body, Guid.NewGuid().ToString());
        using HttpResponseMessage second = await PostAsync(owner, body, Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("OrderItemInProduction", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Guid batchId = (await ReadJsonAsync(first)).GetProperty("id").GetGuid();
        using HttpResponseMessage list = await owner.GetAsync($"{Route}?inProgressForOrders=true&pageSize=200");
        JsonElement page = await ReadJsonAsync(list);
        Assert.Contains(page.GetProperty("items").EnumerateArray(), item => item.GetProperty("batchId").GetGuid() == batchId);
        Assert.All(page.GetProperty("items").EnumerateArray(), item =>
            Assert.True(item.TryGetProperty("sourceOrder", out JsonElement linked) && linked.ValueKind == JsonValueKind.Object));
    }

    [Fact]
    public async Task PostBatch_RetryWithSameKey_ReturnsSameIdAndCreatesOneAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, _, Guid variantId) = await SeedAsync(variantActive: true);
        string key = Guid.NewGuid().ToString();
        object body = NewBody(workflowId, variantId, 2);

        using HttpResponseMessage first = await PostAsync(owner, body, key);
        using HttpResponseMessage retry = await PostAsync(owner, body, key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal(
            (await ReadJsonAsync(first)).GetProperty("id").GetGuid(),
            (await ReadJsonAsync(retry)).GetProperty("id").GetGuid());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(1, await verify.ProductionBatchLines.CountAsync(line => line.VariantId == variantId));
    }

    [Fact]
    public async Task PostBatch_SameKeyChangedBody_ReturnsConflictAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, _, Guid variantId) = await SeedAsync(variantActive: true);
        string key = Guid.NewGuid().ToString();
        using HttpResponseMessage first = await PostAsync(owner, NewBody(workflowId, variantId, 2), key);

        using HttpResponseMessage conflict = await PostAsync(owner, NewBody(workflowId, variantId, 9), key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task PostBatch_MissingIdempotencyKey_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, _, Guid variantId) = await SeedAsync(variantActive: true);

        using HttpResponseMessage response = await PostAsync(owner, NewBody(workflowId, variantId, 1), idempotencyKey: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBatch_MissingCsrfToken_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, _, Guid variantId) = await SeedAsync(variantActive: true);
        using HttpRequestMessage request = new(HttpMethod.Post, Route)
        {
            Content = JsonContent.Create(NewBody(workflowId, variantId, 1)),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        using HttpResponseMessage response = await owner.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBatch_AsStaff_ReturnsForbiddenAndWritesNothingAsync()
    {
        (Guid workflowId, _, Guid variantId) = await SeedAsync(variantActive: true);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            Password);

        using HttpResponseMessage response = await PostAsync(staff, NewBody(workflowId, variantId, 1), Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.ProductionBatches.AnyAsync(batch => batch.ProductionWorkflowId == workflowId));
    }

    [Fact]
    public async Task PostBatch_NoLines_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, _, _) = await SeedAsync(variantActive: true);

        using HttpResponseMessage response = await PostAsync(
            owner,
            new { workflowId, targetDate = TargetDate(7), priority = 1, lines = Array.Empty<object>() },
            Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public async Task PostBatch_NonPositiveQuantity_ReturnsBadRequestAsync(int quantity)
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, _, Guid variantId) = await SeedAsync(variantActive: true);

        using HttpResponseMessage response = await PostAsync(owner, NewBody(workflowId, variantId, quantity), Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBatch_TargetEarlierThanPlannedStart_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, _, Guid variantId) = await SeedAsync(variantActive: true);

        using HttpResponseMessage response = await PostAsync(
            owner,
            new
            {
                workflowId,
                targetDate = TargetDate(3),
                plannedStartDate = TargetDate(5),
                priority = 1,
                lines = new[] { new { variantId, quantity = 1 } },
            },
            Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBatch_ArchivedVariant_ReturnsConflictWithArchivedRecordCodeAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, _, Guid variantId) = await SeedAsync(variantActive: false);

        using HttpResponseMessage response = await PostAsync(owner, NewBody(workflowId, variantId, 1), Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("ArchivedRecord", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.ProductionBatches.AnyAsync(batch => batch.ProductionWorkflowId == workflowId));
    }

    [Fact]
    public async Task PostBatch_UnknownWorkflow_ReturnsNotFoundAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (_, _, Guid variantId) = await SeedAsync(variantActive: true);

        using HttpResponseMessage response = await PostAsync(owner, NewBody(Guid.NewGuid(), variantId, 1), Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PostBatch_Unauthenticated_ReturnsUnauthorizedAsync()
    {
        using HttpClient anonymous = _factory.CreateClient();

        using HttpResponseMessage response = await anonymous.PostAsJsonAsync(Route, new { });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static string TargetDate(int daysAhead) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(daysAhead).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static object NewBody(Guid workflowId, Guid variantId, int quantity) =>
        new
        {
            workflowId,
            targetDate = TargetDate(7),
            priority = 2,
            lines = new[] { new { variantId, quantity } },
        };

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, object body, string? idempotencyKey)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, Route) { Content = JsonContent.Create(body) };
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

    private async Task<(Guid WorkflowId, Guid FirstStageId, Guid VariantId)> SeedAsync(bool variantActive)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Boards-{Guid.NewGuid():N}", ActiveFlag = true };
        WorkflowStage[] stages =
        [
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 1 },
        ];
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = "Board",
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"SKU-{Guid.NewGuid():N}",
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = variantActive,
        };
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(stages);
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        await context.SaveChangesAsync();
        return (workflow.Id, stages[0].Id, variant.Id);
    }
}
