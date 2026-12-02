using System.Net;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Web.Api;

namespace PenguinPlank.UnitTests.Web;

public sealed class PhaseBApiClientTests
{
    private const string CsrfJson = """{"requestToken":"csrf-1","headerName":"X-CSRF-TOKEN"}""";
    private const string IdA = "11111111-1111-1111-1111-111111111111";
    private const string IdB = "22222222-2222-2222-2222-222222222222";
    private static readonly Uri s_origin = new("https://app.example/");
    private static readonly Guid s_idA = Guid.Parse(IdA);
    private static readonly Guid s_idB = Guid.Parse(IdB);

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private static (ApiRequestSender Sender, FakeHttpMessageHandler Handler) Create(
        Func<RecordedRequest, HttpResponseMessage> responder)
    {
        var handler = new FakeHttpMessageHandler(responder);
        var http = new HttpClient(handler) { BaseAddress = s_origin };
        return (new ApiRequestSender(http, new SequentialKeys()), handler);
    }

    private static HttpResponseMessage Route(RecordedRequest request, HttpResponseMessage response) =>
        request.Uri.EndsWith(ApiRequestSender.CsrfPath, StringComparison.Ordinal)
            ? FakeHttpMessageHandler.Json(HttpStatusCode.OK, CsrfJson)
            : response;

    private static RecordedRequest Single(FakeHttpMessageHandler handler) =>
        Assert.Single(handler.Requests, r => !r.Uri.EndsWith(ApiRequestSender.CsrfPath, StringComparison.Ordinal));

    private static HttpResponseMessage Problem(HttpStatusCode status, string errorCode) =>
        FakeHttpMessageHandler.Json(status, $$"""{"status":{{(int)status}},"title":"t","detail":"d","errorCode":"{{errorCode}}","correlationId":"abc"}""");

    [Fact]
    public async Task ListBalancesAsync_Filters_BuildsQueryStringAndSendsNoMutationHeadersAsync()
    {
        var (sender, handler) = Create(_ => FakeHttpMessageHandler.Json(
            HttpStatusCode.OK,
            $$"""{"items":[{"balanceId":"{{IdA}}","variantId":"{{IdA}}","locationId":"{{IdB}}","quantity":4,"eTag":"\"v1\""}],"totalCount":1,"pageNumber":2,"pageSize":10}"""));
        var client = new InventoryApiClient(sender);

        ApiResult<PagedResponse<InventoryBalanceResponse>> result = await client.ListBalancesAsync(
            new InventoryBalanceQuery { VariantId = s_idA, LocationId = s_idB, Paging = new PagingOptions(2, 10, "quantity", Descending: true) });

        Assert.Equal(4, result.Value!.Items.Single().Quantity);
        RecordedRequest request = Assert.Single(handler.Requests);
        Assert.Equal($"https://app.example/api/v1/inventory/balances?variantId={IdA}&locationId={IdB}&page=2&pageSize=10&sort=quantity&desc=true", request.Uri);
        Assert.False(request.Headers.ContainsKey("Idempotency-Key"));
        Assert.False(request.Headers.ContainsKey("X-CSRF-TOKEN"));
    }

    [Fact]
    public async Task ListMovementsAsync_DateFilters_FormatsInvariantIsoValuesAsync()
    {
        var (sender, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, """{"items":[],"totalCount":0,"pageNumber":1,"pageSize":25}"""));
        var client = new InventoryApiClient(sender);

        await client.ListMovementsAsync(new InventoryMovementQuery
        {
            MovementType = "Receipt",
            FromDate = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero),
        });

        Assert.Equal(
            "https://app.example/api/v1/inventory/movements?movementType=Receipt&fromDate=2026-03-01T00%3A00%3A00.0000000%2B00%3A00",
            Single(handler).Uri);
    }

    [Fact]
    public async Task LookupItemAsync_ScannedCode_EscapesCodeAndSendsGetOnlyAsync()
    {
        var (sender, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, """{"found":false,"isArchived":false,"onHand":[]}"""));
        var client = new InventoryApiClient(sender);

        ApiResult<ItemLookupResponse> result = await client.LookupItemAsync("AB 12/3");

        Assert.False(result.Value!.Found);
        RecordedRequest request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://app.example/api/v1/inventory/lookup?code=AB%2012%2F3", request.Uri);
    }

    [Fact]
    public async Task ReceiveStockAsync_Command_SendsCsrfAndGeneratedIdempotencyKeyAsync()
    {
        var (sender, handler) = Create(r => Route(r, FakeHttpMessageHandler.Json(HttpStatusCode.Created, $$"""{"movementId":"{{IdA}}"}""")));
        var client = new InventoryApiClient(sender);

        ApiResult<StockMovementCreatedResponse> result = await client.ReceiveStockAsync(
            new ReceiveStockContract { LocationId = s_idB, Lines = [new StockLineContract { VariantId = s_idA, Quantity = 3 }] });

        Assert.Equal(s_idA, result.Value!.MovementId);
        RecordedRequest post = Single(handler);
        Assert.Equal("https://app.example/api/v1/inventory/receipts", post.Uri);
        Assert.Equal("csrf-1", post.Headers["X-CSRF-TOKEN"]);
        Assert.Equal("key-1", post.Headers["Idempotency-Key"]);
    }

    [Fact]
    public async Task AdjustStockAsync_StaffSession_MapsForbiddenProblemAsync()
    {
        var (sender, _) = Create(r => Route(r, Problem(HttpStatusCode.Forbidden, "Forbidden")));
        var client = new InventoryApiClient(sender);

        ApiResult<StockMovementCreatedResponse> result = await client.AdjustStockAsync(
            new AdjustStockContract { LocationId = s_idB, VariantId = s_idA, SignedQuantity = -1, Reason = "recount" });

        Assert.Equal(ApiErrorKind.Forbidden, result.Error!.Kind);
        Assert.Equal("abc", result.Error.CorrelationId);
    }

    [Fact]
    public async Task ReceiveStockAsync_RetryAfterConnectivityLoss_ReusesCallerKeyAsync()
    {
        int attempts = 0;
        var (sender, handler) = Create(r =>
            r.Uri.EndsWith(ApiRequestSender.CsrfPath, StringComparison.Ordinal)
                ? FakeHttpMessageHandler.Json(HttpStatusCode.OK, CsrfJson)
                : ++attempts == 1
                    ? throw new HttpRequestException("offline")
                    : FakeHttpMessageHandler.Json(HttpStatusCode.Created, $$"""{"movementId":"{{IdA}}"}"""));
        var client = new InventoryApiClient(sender);
        var request = new ReceiveStockContract { LocationId = s_idB, Lines = [new StockLineContract { VariantId = s_idA, Quantity = 1 }] };

        ApiResult<StockMovementCreatedResponse> first = await client.ReceiveStockAsync(request, "pending-key");
        ApiResult<StockMovementCreatedResponse> second = await client.ReceiveStockAsync(request, "pending-key");

        Assert.Equal(ApiErrorKind.Connectivity, first.Error!.Kind);
        Assert.True(second.IsSuccess);
        string[] keys = [.. handler.Requests.Where(r => r.Method == HttpMethod.Post).Select(r => r.Headers["Idempotency-Key"])];
        Assert.Equal(["pending-key", "pending-key"], keys);
    }

    [Fact]
    public async Task TransitionLineAsync_Command_SendsQuotedIfMatchToLineRouteAsync()
    {
        var (sender, handler) = Create(r => Route(r, FakeHttpMessageHandler.Json(
            HttpStatusCode.OK, $$"""{"lineId":"{{IdB}}","currentStageId":"{{IdA}}","eTag":"v9"}""")));
        var client = new ProductionApiClient(sender);

        ApiResult<LineProgressResponse> result = await client.TransitionLineAsync(
            s_idA, s_idB, new StageTransitionContract { TargetStageId = s_idA }, "v8");

        Assert.Equal("v9", result.Value!.ETag);
        RecordedRequest post = Single(handler);
        Assert.Equal($"https://app.example/api/v1/production-batches/{IdA}/lines/{IdB}/transition", post.Uri);
        Assert.Equal("\"v8\"", post.Headers["If-Match"]);
        Assert.Equal("csrf-1", post.Headers["X-CSRF-TOKEN"]);
    }

    [Fact]
    public async Task SplitLineAsync_StaleLine_ReturnsStaleVersionAsync()
    {
        var (sender, _) = Create(r => Route(r, Problem(HttpStatusCode.PreconditionFailed, "StaleVersion")));
        var client = new ProductionApiClient(sender);

        ApiResult<SplitLineResponse> result = await client.SplitLineAsync(s_idA, s_idB, new SplitLineContract { Quantities = [1, 2] }, "old");

        Assert.True(result.Error!.IsStaleVersion);
    }

    [Fact]
    public async Task UpdateWorkflowAsync_Edit_UsesPutWithIfMatchAsync()
    {
        var (sender, handler) = Create(r => Route(r, new HttpResponseMessage(HttpStatusCode.NoContent)));
        var client = new ProductionApiClient(sender);

        ApiResult result = await client.UpdateWorkflowAsync(s_idA, new UpdateWorkflowContract { Name = "Standard" }, "v2");

        Assert.True(result.IsSuccess);
        RecordedRequest put = Single(handler);
        Assert.Equal(HttpMethod.Put, put.Method);
        Assert.Equal("\"v2\"", put.Headers["If-Match"]);
    }

    [Fact]
    public async Task ListBatchesAsync_Filters_FormatsDatesAsync()
    {
        var (sender, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, """{"items":[],"totalCount":0,"pageNumber":1,"pageSize":25}"""));
        var client = new ProductionApiClient(sender);

        await client.ListBatchesAsync(new ProductionBatchListQuery { Status = "InProgress", Priority = 1, TargetTo = new DateOnly(2026, 5, 9) });

        Assert.Equal("https://app.example/api/v1/production-batches?status=InProgress&priority=1&targetTo=2026-05-09", Single(handler).Uri);
    }

    [Fact]
    public async Task CancelEventAsync_BodylessCommand_SendsCsrfKeyAndNoContentAsync()
    {
        var (sender, handler) = Create(r => Route(r, FakeHttpMessageHandler.Json(
            HttpStatusCode.OK,
            $$"""{"eventId":"{{IdA}}","isCanceled":true,"stockToReturn":[{"variantId":"{{IdB}}","quantity":2,"pieceIds":[]}]}""")));
        var client = new MarketsApiClient(sender);

        ApiResult<CancelEventResponse> result = await client.CancelEventAsync(s_idA);

        Assert.Equal(2, result.Value!.StockToReturn.Single().Quantity);
        RecordedRequest post = Single(handler);
        Assert.Equal($"https://app.example/api/v1/events/{IdA}/cancel", post.Uri);
        Assert.Equal("csrf-1", post.Headers["X-CSRF-TOKEN"]);
        Assert.Equal("key-1", post.Headers["Idempotency-Key"]);
        Assert.Equal(string.Empty, post.Body);
    }

    [Fact]
    public async Task ReleaseAllocationAsync_Command_SendsIfMatchAndMapsNoContentAsync()
    {
        var (sender, handler) = Create(r => Route(r, new HttpResponseMessage(HttpStatusCode.NoContent)));
        var client = new MarketsApiClient(sender);

        ApiResult result = await client.ReleaseAllocationAsync(s_idA, "v3");

        Assert.True(result.IsSuccess);
        RecordedRequest post = Single(handler);
        Assert.Equal($"https://app.example/api/v1/allocations/{IdA}/release", post.Uri);
        Assert.Equal("\"v3\"", post.Headers["If-Match"]);
    }

    [Fact]
    public async Task CheckPackingItemAsync_Stale_ReturnsStaleVersionWithoutSuccessAsync()
    {
        var (sender, handler) = Create(r => Route(r, Problem(HttpStatusCode.PreconditionFailed, "StaleVersion")));
        var client = new MarketsApiClient(sender);

        ApiResult result = await client.CheckPackingItemAsync(s_idA, new CheckPackingItemContract { IsChecked = true }, "v1");

        Assert.False(result.IsSuccess);
        Assert.True(result.Error!.IsStaleVersion);
        Assert.Equal($"https://app.example/api/v1/packing-items/{IdA}/check", Single(handler).Uri);
    }

    [Fact]
    public async Task UpdateEventAsync_Edit_UsesPatchWithIfMatchAsync()
    {
        var (sender, handler) = Create(r => Route(r, new HttpResponseMessage(HttpStatusCode.NoContent)));
        var client = new MarketsApiClient(sender);

        ApiResult result = await client.UpdateEventAsync(s_idA, new EventContract { Name = "Fair" }, "v4");

        Assert.True(result.IsSuccess);
        RecordedRequest patch = Single(handler);
        Assert.Equal(HttpMethod.Patch, patch.Method);
        Assert.Equal("\"v4\"", patch.Headers["If-Match"]);
    }

    [Fact]
    public async Task ListEventsAsync_Filters_FormatsStatusAndDatesAsync()
    {
        var (sender, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, """{"items":[],"totalCount":0,"pageNumber":1,"pageSize":25}"""));
        var client = new MarketsApiClient(sender);

        await client.ListEventsAsync(new EventListQuery { Status = "Confirmed", StartFrom = new DateOnly(2026, 6, 1) });

        Assert.Equal("https://app.example/api/v1/events?status=Confirmed&startFrom=2026-06-01", Single(handler).Uri);
    }

    [Fact]
    public async Task GetPackingListAsync_Read_UsesEventPackingListRouteAsync()
    {
        var (sender, handler) = Create(_ => FakeHttpMessageHandler.Json(
            HttpStatusCode.OK,
            $$"""{"eventId":"{{IdA}}","eventName":"Fair","products":[],"consumables":[],"equipment":[],"shortageCount":1,"missingEquipmentCount":0,"unfinishedProductCount":0}"""));
        var client = new MarketsApiClient(sender);

        ApiResult<PackingListResponse> result = await client.GetPackingListAsync(s_idA);

        Assert.Equal(1, result.Value!.ShortageCount);
        Assert.Equal($"https://app.example/api/v1/events/{IdA}/packing-list", Single(handler).Uri);
    }

    [Fact]
    public async Task RecordSaleAsync_ServerRejects_ReturnsErrorAndNoValueAsync()
    {
        var (sender, _) = Create(r => Route(r, Problem(HttpStatusCode.Conflict, "InsufficientStock")));
        var client = new SalesApiClient(sender);

        ApiResult<SaleResponse> result = await client.RecordSaleAsync(new SaleContract { Channel = "Event" }, "sale-key");

        Assert.False(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.Equal(ApiErrorKind.Conflict, result.Error!.Kind);
        Assert.Equal("InsufficientStock", result.Error.ErrorCode);
    }

    [Fact]
    public async Task RecordSaleAsync_Offline_ReturnsConnectivityAndSendsOnceAsync()
    {
        var (sender, handler) = Create(r =>
            r.Uri.EndsWith(ApiRequestSender.CsrfPath, StringComparison.Ordinal)
                ? FakeHttpMessageHandler.Json(HttpStatusCode.OK, CsrfJson)
                : throw new HttpRequestException("offline"));
        var client = new SalesApiClient(sender);

        ApiResult<SaleResponse> result = await client.RecordSaleAsync(new SaleContract { Channel = "Event" });

        Assert.Equal(ApiErrorKind.Connectivity, result.Error!.Kind);
        Assert.Single(handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ReverseSaleAsync_Command_PostsReasonToReversalRouteAsync()
    {
        var (sender, handler) = Create(r => Route(r, Problem(HttpStatusCode.Forbidden, "Forbidden")));
        var client = new SalesApiClient(sender);

        ApiResult<SaleReversalResponse> result = await client.ReverseSaleAsync(s_idA, new SaleReversalContract { Reason = "mistake" });

        Assert.Equal(ApiErrorKind.Forbidden, result.Error!.Kind);
        RecordedRequest post = Single(handler);
        Assert.Equal($"https://app.example/api/v1/sales/{IdA}/reversal", post.Uri);
        Assert.Contains("mistake", post.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CloseEventAsync_RateLimited_MapsRateLimitedAsync()
    {
        var (sender, handler) = Create(r => Route(r, Problem(HttpStatusCode.TooManyRequests, "RateLimited")));
        var client = new ReconciliationApiClient(sender);

        ApiResult<EventReconciliationResponse> result = await client.CloseEventAsync(s_idA);

        Assert.Equal(ApiErrorKind.RateLimited, result.Error!.Kind);
        Assert.Equal($"https://app.example/api/v1/events/{IdA}/close", Single(handler).Uri);
    }

    [Fact]
    public async Task RecordCountAsync_Command_PostsToCountRouteAsync()
    {
        var (sender, handler) = Create(r => Route(r, Problem(HttpStatusCode.UnprocessableEntity, "Validation")));
        var client = new ReconciliationApiClient(sender);

        await client.RecordCountAsync(s_idA, new EventCountContract { VariantId = s_idB, CountedQuantity = 5 });

        RecordedRequest post = Single(handler);
        Assert.Equal($"https://app.example/api/v1/events/{IdA}/reconciliation/count", post.Uri);
        Assert.Equal("key-1", post.Headers["Idempotency-Key"]);
    }

    [Fact]
    public async Task SearchAsync_Text_SendsQueryAndPagingWithoutSortAsync()
    {
        var (sender, handler) = Create(_ => FakeHttpMessageHandler.Json(HttpStatusCode.OK, """{"items":[],"totalCount":0,"pageNumber":1,"pageSize":10}"""));
        var client = new DashboardApiClient(sender);

        await client.SearchAsync("oak plank", new PagingOptions(Page: 2, PageSize: 10, Sort: "ignored"));

        Assert.Equal("https://app.example/api/v1/search?q=oak%20plank&page=2&pageSize=10", Single(handler).Uri);
    }

    [Fact]
    public async Task GetDashboardAsync_Read_ReadsPanelsAsync()
    {
        var (sender, handler) = Create(_ => FakeHttpMessageHandler.Json(
            HttpStatusCode.OK,
            """{"generatedAtUtc":"2026-05-01T00:00:00+00:00","nextEvents":[],"productionDeadlines":[],"blockedStages":[],"shortages":[],"missingEquipment":[],"unpackedConsumables":[]}"""));
        var client = new DashboardApiClient(sender);

        ApiResult<PenguinPlank.Contracts.Dashboard.DashboardResponse> result = await client.GetDashboardAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal("https://app.example/api/v1/dashboard", Single(handler).Uri);
    }
}
