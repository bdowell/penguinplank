using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of canceling (<c>POST /production-batches/{id}/cancel</c>) and deleting
/// (<c>DELETE /production-batches/{id}</c>) a production batch over the real HTTP pipeline and an isolated SQL Server
/// database: Owner only, If-Match required, a canceled batch keeps its history and stops moving, and only a batch with
/// no recorded work can be deleted.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class BatchRemovalApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string BatchRoute = "/api/v1/production-batches";

    private readonly AcceptanceApiFactory _factory;

    public BatchRemovalApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Delete_UntouchedBatch_RemovesBatchAndLinesAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid batchId, JsonElement batch) = await CreateBatchAsync(owner);
        Assert.True(batch.GetProperty("canDelete").GetBoolean());

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Delete, $"{BatchRoute}/{batchId}", body: null, ETagOf(batch));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.ProductionBatches.AnyAsync(candidate => candidate.Id == batchId));
        Assert.False(await verify.ProductionBatchLines.AnyAsync(line => line.ProductionBatchId == batchId));
        using HttpResponseMessage read = await owner.GetAsync($"{BatchRoute}/{batchId}");
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
    }

    [Fact]
    public async Task Delete_AfterAStageMove_IsRefusedButCancelSucceedsAndKeepsHistoryAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid batchId, JsonElement batch, Guid secondStage) = await CreateBatchWithStagesAsync(owner);
        JsonElement line = batch.GetProperty("lines")[0];
        Guid lineId = line.GetProperty("lineId").GetGuid();
        using (HttpResponseMessage moved = await SendAsync(
            owner,
            HttpMethod.Post,
            $"{BatchRoute}/{batchId}/lines/{lineId}/transition",
            new { targetStageId = secondStage },
            line.GetProperty("eTag").GetString()))
        {
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        }

        JsonElement afterMove = await GetJsonAsync(owner, $"{BatchRoute}/{batchId}");
        Assert.False(afterMove.GetProperty("canDelete").GetBoolean());
        using HttpResponseMessage delete = await SendAsync(owner, HttpMethod.Delete, $"{BatchRoute}/{batchId}", body: null, ETagOf(afterMove));
        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);

        using HttpResponseMessage cancel = await SendAsync(
            owner,
            HttpMethod.Post,
            $"{BatchRoute}/{batchId}/cancel",
            new { reason = "Customer order canceled" },
            ETagOf(afterMove));

        Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
        JsonElement canceled = await GetJsonAsync(owner, $"{BatchRoute}/{batchId}");
        Assert.Equal(BatchRemovalPolicy.CanceledBatchStatus, canceled.GetProperty("status").GetString());
        Assert.Equal("Customer order canceled", canceled.GetProperty("cancelReason").GetString());
        Assert.Equal(LineDispositions.Canceled, canceled.GetProperty("lines")[0].GetProperty("disposition").GetString());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.True(await verify.StageHistories.AnyAsync(history => history.ProductionBatchLineId == lineId));

        // A canceled batch's lines no longer move between stages.
        JsonElement canceledLine = canceled.GetProperty("lines")[0];
        using HttpResponseMessage moveAgain = await SendAsync(
            owner,
            HttpMethod.Post,
            $"{BatchRoute}/{batchId}/lines/{lineId}/transition",
            new { targetStageId = secondStage },
            canceledLine.GetProperty("eTag").GetString());
        Assert.NotEqual(HttpStatusCode.OK, moveAgain.StatusCode);
    }

    [Fact]
    public async Task Cancel_WithoutReason_ReturnsBadRequestAndChangesNothingAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid batchId, JsonElement batch) = await CreateBatchAsync(owner);

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, $"{BatchRoute}/{batchId}/cancel", new { reason = " " }, ETagOf(batch));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Planned", (await GetJsonAsync(owner, $"{BatchRoute}/{batchId}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Delete_StaleIfMatch_ReturnsPreconditionFailedAndKeepsBatchAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid batchId, JsonElement batch) = await CreateBatchAsync(owner);
        await using (PenguinPlankDbContext change = _factory.CreateContext())
        {
            ProductionBatch stored = await change.ProductionBatches.SingleAsync(candidate => candidate.Id == batchId);
            stored.Priority += 1;
            await change.SaveChangesAsync();
        }

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Delete, $"{BatchRoute}/{batchId}", body: null, ETagOf(batch));

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.True(await verify.ProductionBatches.AnyAsync(candidate => candidate.Id == batchId));
    }

    [Fact]
    public async Task CancelAndDelete_AsStaffOrWithoutIfMatch_AreRefusedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid batchId, JsonElement batch) = await CreateBatchAsync(owner);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);

        using HttpResponseMessage staffCancel = await SendAsync(staff, HttpMethod.Post, $"{BatchRoute}/{batchId}/cancel", new { reason = "x" }, ETagOf(batch));
        using HttpResponseMessage staffDelete = await SendAsync(staff, HttpMethod.Delete, $"{BatchRoute}/{batchId}", body: null, ETagOf(batch));
        using HttpResponseMessage noIfMatch = await SendAsync(owner, HttpMethod.Delete, $"{BatchRoute}/{batchId}", body: null, ifMatch: null);

        Assert.Equal(HttpStatusCode.Forbidden, staffCancel.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, staffDelete.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noIfMatch.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.True(await verify.ProductionBatches.AnyAsync(candidate => candidate.Id == batchId));
    }

    private static string ETagOf(JsonElement batch) => batch.GetProperty("eTag").GetString()!;

    private async Task<(Guid BatchId, JsonElement Batch)> CreateBatchAsync(HttpClient owner)
    {
        (Guid batchId, JsonElement batch, _) = await CreateBatchWithStagesAsync(owner);
        return (batchId, batch);
    }

    private async Task<(Guid BatchId, JsonElement Batch, Guid SecondStageId)> CreateBatchWithStagesAsync(HttpClient owner)
    {
        Guid workflowId;
        Guid secondStage;
        Guid variantId;
        await using (PenguinPlankDbContext context = _factory.CreateContext())
        {
            var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Removal-{Guid.NewGuid():N}", ActiveFlag = true };
            WorkflowStage[] stages =
            [
                new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Cut", SequenceOrder = 0 },
                new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 1 },
            ];
            var product = new Product { Id = Guid.NewGuid(), Name = "Board", PublicationState = PublicationState.Draft, ActiveFlag = true };
            var variant = new ProductVariant
            {
                Id = Guid.NewGuid(),
                ProductId = product.Id,
                Sku = $"RM-{Guid.NewGuid():N}",
                TrackingMode = TrackingMode.Quantity,
                UnitOfMeasure = "each",
                ActiveFlag = true,
            };
            context.ProductionWorkflows.Add(workflow);
            context.WorkflowStages.AddRange(stages);
            context.Products.Add(product);
            context.ProductVariants.Add(variant);
            await context.SaveChangesAsync();
            workflowId = workflow.Id;
            secondStage = stages[1].Id;
            variantId = variant.Id;
        }

        using HttpRequestMessage request = new(HttpMethod.Post, BatchRoute)
        {
            Content = JsonContent.Create(new
            {
                workflowId,
                targetDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                priority = 2,
                lines = new[] { new { variantId, quantity = 3 } },
            }),
        };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(owner));
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using HttpResponseMessage created = await owner.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Guid batchId = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();
        return (batchId, await GetJsonAsync(owner, $"{BatchRoute}/{batchId}"), secondStage);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string uri, object? body, string? ifMatch)
    {
        using HttpRequestMessage request = new(method, uri);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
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
