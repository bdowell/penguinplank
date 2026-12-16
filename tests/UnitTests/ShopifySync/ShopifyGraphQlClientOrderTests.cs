using System.Text.Json;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;
namespace UnitTests.ShopifySync;

public partial class ShopifyGraphQlClientTests
{
    private const string OrderPage1 = """
        {"data":{"orders":{"pageInfo":{"hasNextPage":true,"endCursor":"o1"},"nodes":[
          {"id":"gid://shopify/Order/1","name":"#1001","createdAt":"2026-12-01T10:00:00Z","cancelledAt":null,"closed":false,
           "displayFinancialStatus":"PAID","displayFulfillmentStatus":"PARTIALLY_FULFILLED","tags":["wholesale","Faire"],"sourceName":"web",
           "lineItems":{"pageInfo":{"hasNextPage":true,"endCursor":"l1"},"nodes":[
             {"id":"gid://shopify/LineItem/11","title":"Bread board","variantTitle":"Cherry","sku":"BB-CH-01","currentQuantity":3,"unfulfilledQuantity":2,"variant":{"id":"gid://shopify/ProductVariant/7"}}]}}]}}}
        """;

    private const string OrderPage2 = """
        {"data":{"orders":{"pageInfo":{"hasNextPage":false,"endCursor":"o2"},"nodes":[
          {"id":"gid://shopify/Order/2","name":"#1002","createdAt":"2026-12-02T10:00:00Z","cancelledAt":null,"closed":false,
           "displayFinancialStatus":"PENDING","displayFulfillmentStatus":"UNFULFILLED","tags":[],"sourceName":null,
           "lineItems":{"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[
             {"id":"gid://shopify/LineItem/21","title":"Custom engraving","variantTitle":null,"sku":null,"currentQuantity":1,"unfulfilledQuantity":1,"variant":null}]}}]}}}
        """;

    private const string MoreLines = """
        {"data":{"order":{"lineItems":{"pageInfo":{"hasNextPage":false,"endCursor":"l2"},"nodes":[
          {"id":"gid://shopify/LineItem/12","title":"Cheese board","variantTitle":"Walnut","sku":"CB-WA-01","currentQuantity":1,"unfulfilledQuantity":1,"variant":{"id":"gid://shopify/ProductVariant/8"}}]}}}}
        """;

    private const string FulfillmentPage1 = """
        {"data":{"fulfillmentOrders":{"pageInfo":{"hasNextPage":true,"endCursor":"f1"},"nodes":[
          {"id":"gid://shopify/FulfillmentOrder/1","orderId":"gid://shopify/Order/1","status":"OPEN","fulfillBy":"2026-12-12T00:00:00Z",
           "assignedLocation":{"location":{"id":"gid://shopify/Location/1"}},"fulfillmentHolds":[],
           "lineItems":{"pageInfo":{"hasNextPage":true,"endCursor":"fl1"},"nodes":[{"remainingQuantity":2,"lineItem":{"id":"gid://shopify/LineItem/11"}}]}}]}}}
        """;

    private const string FulfillmentPage2 = """
        {"data":{"fulfillmentOrders":{"pageInfo":{"hasNextPage":false,"endCursor":"f2"},"nodes":[
          {"id":"gid://shopify/FulfillmentOrder/2","orderId":"gid://shopify/Order/2","status":"ON_HOLD","fulfillBy":null,
           "assignedLocation":{"location":{"id":"gid://shopify/Location/2"}},"fulfillmentHolds":[{"reason":"AWAITING_PAYMENT"}],
           "lineItems":{"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[{"remainingQuantity":1,"lineItem":{"id":"gid://shopify/LineItem/21"}}]}}]}}}
        """;

    private const string MoreFulfillmentLines = """
        {"data":{"fulfillmentOrder":{"lineItems":{"pageInfo":{"hasNextPage":false,"endCursor":"fl2"},"nodes":[{"remainingQuantity":1,"lineItem":{"id":"gid://shopify/LineItem/12"}}]}}}}
        """;

    private const string Denied = """{"errors":[{"message":"Access denied for fulfillmentOrders field.","extensions":{"code":"ACCESS_DENIED"}}]}""";

    [Fact]
    public async Task ReadOpenOrders_FollowsEveryPageOfOrdersLinesAndFulfillmentOrdersAsync()
    {
        var handler = new FakeShopify(body => Route(body, fulfillment: true));

        Result<ShopifyOrderFeed> result = await CreateClient(handler).ReadOpenOrdersAsync(s_store, CancellationToken.None);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.True(result.Value.FulfillmentOrdersRead);
        Assert.Equal(["#1001", "#1002"], result.Value.Orders.Select(order => order.Name));
        ShopifyFeedOrder first = result.Value.Orders[0];
        Assert.Equal(["gid://shopify/LineItem/11", "gid://shopify/LineItem/12"], first.Lines.Select(line => line.LineItemId));
        Assert.Equal((3, 2, "gid://shopify/ProductVariant/7"), (first.Lines[0].CurrentQuantity, first.Lines[0].Unfulfilled, first.Lines[0].ShopifyVariantId));
        Assert.Equal("wholesale, Faire", first.Tags);
        Assert.Equal(["gid://shopify/LineItem/11", "gid://shopify/LineItem/12"], first.Assignments!.Select(item => item.LineItemId));
        Assert.All(first.Assignments!, item => Assert.Equal(new DateTimeOffset(2026, 12, 12, 0, 0, 0, TimeSpan.Zero), item.FulfillByUtc));
        ShopifyFeedAssignment held = Assert.Single(result.Value.Orders[1].Assignments!);
        Assert.Equal(("ON_HOLD", "AWAITING_PAYMENT", "gid://shopify/Location/2"), (held.Status, held.HoldReason, held.LocationId));
        Assert.Null(result.Value.Orders[1].Lines[0].ShopifyVariantId);

        // Two order pages, one extra line page, two fulfillment order pages, one extra fulfillment line page and the optional
        // customer-name read (which this fake does not answer, so names stay unread without failing the orders); nothing written.
        Assert.Equal(7, handler.Requests.Count);
        Assert.DoesNotContain(handler.Requests, request => request.Body.Contains("mutation", StringComparison.Ordinal));
        using JsonDocument firstRequest = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal("status:open", firstRequest.RootElement.GetProperty("variables").GetProperty("query").GetString());
    }

    [Fact]
    public async Task ReadOpenOrders_FulfillmentOrdersDenied_ReturnsOrdersWithLocationsUnverifiedAsync()
    {
        var handler = new FakeShopify(body => Route(body, fulfillment: false));

        Result<ShopifyOrderFeed> result = await CreateClient(handler).ReadOpenOrdersAsync(s_store, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.FulfillmentOrdersRead);
        Assert.All(result.Value.Orders, order => Assert.Null(order.Assignments));
        Assert.Equal(2, result.Value.Orders.Count);
    }

    [Fact]
    public async Task ReadOpenOrders_OrdersDenied_NamesThePermissionAsync()
    {
        var handler = new FakeShopify(_ => """{"errors":[{"message":"Access denied for orders field.","extensions":{"code":"ACCESS_DENIED"}}]}""");

        Result<ShopifyOrderFeed> result = await CreateClient(handler).ReadOpenOrdersAsync(s_store, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains("read_orders", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadOpenOrders_PageWithoutACursor_FailsInsteadOfReturningPartOfTheOrdersAsync()
    {
        var handler = new FakeShopify(body => body.Contains("query OpenOrders", StringComparison.Ordinal)
            ? OrderPage2.Replace("\"hasNextPage\":false,\"endCursor\":\"o2\"", "\"hasNextPage\":true,\"endCursor\":null", StringComparison.Ordinal)
            : Route(body, fulfillment: true));

        Result<ShopifyOrderFeed> result = await CreateClient(handler).ReadOpenOrdersAsync(s_store, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains("incomplete pagination", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadOpenOrders_FailedLaterPage_FailsTheWholeReadAsync()
    {
        var handler = new FakeShopify(body => body.Contains("\"cursor\":\"o1\"", StringComparison.Ordinal) ? """{"data":{"orders":null}}""" : Route(body, fulfillment: true));

        Result<ShopifyOrderFeed> result = await CreateClient(handler).ReadOpenOrdersAsync(s_store, CancellationToken.None);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task ReadStatuses_ReadsEachOrderAndReportsMissingOnesAsync()
    {
        var handler = new FakeShopify(body => body.Contains("Order/1", StringComparison.Ordinal)
            ? """{"data":{"order":{"id":"gid://shopify/Order/1","cancelledAt":"2026-12-09T10:00:00Z","closed":true,"displayFulfillmentStatus":"UNFULFILLED"}}}"""
            : """{"data":{"order":null}}""");

        Result<IReadOnlyList<ShopifyOrderStatus>> result = await CreateClient(handler).ReadStatusesAsync(s_store, ["gid://shopify/Order/1", "gid://shopify/Order/9"], CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [
                new ShopifyOrderStatus("gid://shopify/Order/1", true, new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero), true, "UNFULFILLED"),
                new ShopifyOrderStatus("gid://shopify/Order/9", false, null, false, null),
            ],
            result.Value);
    }

    private static string Route(string body, bool fulfillment)
    {
        if (body.Contains("query OpenOrders", StringComparison.Ordinal))
        {
            return body.Contains("\"cursor\":\"o1\"", StringComparison.Ordinal) ? OrderPage2 : OrderPage1;
        }

        if (body.Contains("query MoreOrderLines", StringComparison.Ordinal))
        {
            return MoreLines;
        }

        if (!fulfillment)
        {
            return Denied;
        }

        if (body.Contains("query OpenFulfillmentOrders", StringComparison.Ordinal))
        {
            return body.Contains("\"cursor\":\"f1\"", StringComparison.Ordinal) ? FulfillmentPage2 : FulfillmentPage1;
        }

        return MoreFulfillmentLines;
    }
}
