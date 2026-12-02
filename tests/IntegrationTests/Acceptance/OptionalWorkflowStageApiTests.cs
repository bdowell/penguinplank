using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of optional workflow stages over the real HTTP pipeline and an isolated SQL Server database: the
/// optional flag round trips through the workflow endpoints, a batch can leave optional stages out, required stages
/// cannot be skipped, and a batch's lines only move between the stages that batch includes.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class OptionalWorkflowStageApiTests
{
    private const string WorkflowRoute = "/api/v1/production-workflows";
    private const string BatchRoute = "/api/v1/production-batches";

    private readonly AcceptanceApiFactory _factory;

    public OptionalWorkflowStageApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OptionalStage_FlagRoundTripsAndEditKeepsItAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, JsonElement workflow) = await CreateWorkflowAsync(owner);

        Assert.Equal([false, true, true, false], Stages(workflow).Select(stage => stage.GetProperty("isOptional").GetBoolean()));

        JsonElement[] stages = Stages(workflow);
        object edit = new
        {
            name = workflow.GetProperty("name").GetString(),
            activeFlag = true,
            stages = stages.Select((stage, index) => new
            {
                stageId = stage.GetProperty("stageId").GetGuid(),
                name = stage.GetProperty("name").GetString(),
                isOptional = index == 3,
            }),
        };
        using HttpResponseMessage saved = await SendAsync(
            owner,
            HttpMethod.Put,
            $"{WorkflowRoute}/{workflowId}",
            edit,
            idempotencyKey: null,
            ifMatch: workflow.GetProperty("eTag").GetString());

        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        JsonElement after = await GetJsonAsync(owner, $"{WorkflowRoute}/{workflowId}");
        Assert.Equal([false, false, false, true], Stages(after).Select(stage => stage.GetProperty("isOptional").GetBoolean()));
    }

    [Fact]
    public async Task PostWorkflow_EveryStageOptional_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await SendAsync(
            owner,
            HttpMethod.Post,
            WorkflowRoute,
            new { name = $"All optional {Guid.NewGuid():N}", stages = new[] { new { name = "Oiling", isOptional = true } } },
            Guid.NewGuid().ToString(),
            ifMatch: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostBatch_SkippingOptionalStages_LeavesThemOutAndLinesMoveOnlyBetweenIncludedStagesAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, JsonElement workflow) = await CreateWorkflowAsync(owner);
        JsonElement[] stages = Stages(workflow);
        Guid planned = StageId(stages, "Planned");
        Guid glueUp = StageId(stages, "Glue-up");
        Guid oiling = StageId(stages, "Oiling");
        Guid sanding = StageId(stages, "Sanding");
        Guid variantId = await SeedVariantAsync();

        using HttpResponseMessage created = await SendAsync(
            owner,
            HttpMethod.Post,
            BatchRoute,
            BatchBody(workflowId, variantId, skippedStageIds: [glueUp, oiling]),
            Guid.NewGuid().ToString(),
            ifMatch: null);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Guid batchId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();
        JsonElement batch = await GetJsonAsync(owner, $"{BatchRoute}/{batchId}");
        Assert.Equal(
            ["Planned", "Sanding"],
            batch.GetProperty("stages").EnumerateArray().Select(stage => stage.GetProperty("name").GetString()));
        JsonElement line = batch.GetProperty("lines")[0];
        Assert.Equal(planned, line.GetProperty("currentStageId").GetGuid());

        string lineRoute = $"{BatchRoute}/{batchId}/lines/{line.GetProperty("lineId").GetGuid()}/transition";
        using HttpResponseMessage intoSkipped = await SendAsync(
            owner,
            HttpMethod.Post,
            lineRoute,
            new { targetStageId = glueUp },
            idempotencyKey: null,
            ifMatch: line.GetProperty("eTag").GetString());
        using HttpResponseMessage intoIncluded = await SendAsync(
            owner,
            HttpMethod.Post,
            lineRoute,
            new { targetStageId = sanding },
            idempotencyKey: null,
            ifMatch: line.GetProperty("eTag").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, intoSkipped.StatusCode);
        Assert.Equal(HttpStatusCode.OK, intoIncluded.StatusCode);
    }

    [Fact]
    public async Task PostBatch_SkippingRequiredStage_ReturnsBadRequestAndCreatesNothingAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid workflowId, JsonElement workflow) = await CreateWorkflowAsync(owner);
        Guid sanding = StageId(Stages(workflow), "Sanding");
        Guid variantId = await SeedVariantAsync();

        using HttpResponseMessage response = await SendAsync(
            owner,
            HttpMethod.Post,
            BatchRoute,
            BatchBody(workflowId, variantId, skippedStageIds: [sanding]),
            Guid.NewGuid().ToString(),
            ifMatch: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Sanding", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(verify.ProductionBatches.Any(batch => batch.ProductionWorkflowId == workflowId));
    }

    private static object BatchBody(Guid workflowId, Guid variantId, Guid[] skippedStageIds) => new
    {
        workflowId,
        targetDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        priority = 2,
        lines = new[] { new { variantId, quantity = 5 } },
        skippedStageIds,
    };

    private static JsonElement[] Stages(JsonElement workflow) => [.. workflow.GetProperty("stages").EnumerateArray()];

    private static Guid StageId(JsonElement[] stages, string name) =>
        stages.Single(stage => stage.GetProperty("name").GetString() == name).GetProperty("stageId").GetGuid();

    private static async Task<(Guid Id, JsonElement Body)> CreateWorkflowAsync(HttpClient owner)
    {
        object body = new
        {
            name = $"Optional stages {Guid.NewGuid():N}",
            stages = new object[]
            {
                new { name = "Planned" },
                new { name = "Glue-up", expectedWaitHours = 24, isOptional = true },
                new { name = "Oiling", expectedWaitHours = 72, isOptional = true },
                new { name = "Sanding" },
            },
        };
        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, WorkflowRoute, body, Guid.NewGuid().ToString(), ifMatch: null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Guid id = (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
        return (id, await GetJsonAsync(owner, $"{WorkflowRoute}/{id}"));
    }

    private async Task<Guid> SeedVariantAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var product = new Product { Id = Guid.NewGuid(), Name = "Bat holder", PublicationState = PublicationState.Draft, ActiveFlag = true };
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"BAT-{Guid.NewGuid():N}",
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        await context.SaveChangesAsync();
        return variant.Id;
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string uri,
        object body,
        string? idempotencyKey,
        string? ifMatch)
    {
        using HttpRequestMessage request = new(method, uri) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string uri)
    {
        using HttpResponseMessage response = await client.GetAsync(uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }
}
