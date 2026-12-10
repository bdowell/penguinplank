using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.ShopifySync;

namespace UnitTests.ShopifySync;

/// <summary>The read-only Shopify GraphQL client against mocked Shopify responses.</summary>
public partial class ShopifyGraphQlClientTests
{
    private const string Token = "shpat_super_secret_token";

    private static readonly ShopifyStore s_store = new("demo-shop", "2025-01", "main");

    [Fact]
    public async Task FetchCatalog_PagesProductsAndReadsLocationsAndLevelsAsync()
    {
        var handler = new FakeShopify(query =>
        {
            if (query.Contains("inventoryLevels", StringComparison.Ordinal))
            {
                return """{"data":{"location":{"inventoryLevels":{"nodes":[{"item":{"id":"gid://shopify/InventoryItem/1"},"quantities":[{"name":"available","quantity":7}]}],"pageInfo":{"hasNextPage":false,"endCursor":null}}}}}""";
            }

            if (query.Contains("locations(", StringComparison.Ordinal))
            {
                return """{"data":{"locations":{"nodes":[{"id":"gid://shopify/Location/9","name":"Warehouse"}],"pageInfo":{"hasNextPage":false,"endCursor":null}}}}""";
            }

            bool secondPage = HandlerCursor(query) is not null;
            string handle = secondPage ? "b" : "a";
            string next = secondPage ? "false" : "true";
            return """{"data":{"products":{"nodes":[{"id":"gid://shopify/Product/@H","handle":"@H","title":"T","options":[{"name":"Size","position":1}],"variants":{"nodes":[{"id":"gid://shopify/ProductVariant/@H","sku":"S-@H","selectedOptions":[{"name":"Size","value":"M"}],"inventoryItem":{"id":"gid://shopify/InventoryItem/1"}}],"pageInfo":{"hasNextPage":false,"endCursor":null}}}],"pageInfo":{"hasNextPage":@N,"endCursor":"c1"}}}}""".Replace("@H", handle, StringComparison.Ordinal).Replace("@N", next, StringComparison.Ordinal);
        });

        Result<ShopifyCatalogSnapshot> result = await CreateClient(handler).FetchCatalogAsync(s_store, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(["a", "b"], result.Value.Products.Select(product => product.Handle));
        Assert.Equal(["M"], result.Value.Products[0].Variants[0].OptionValues);
        Assert.Equal(new ShopifyInventoryLevel("gid://shopify/InventoryItem/1", "gid://shopify/Location/9", 7), Assert.Single(result.Value.Levels));
        Assert.All(handler.Requests, request => Assert.Equal(Token, request.Token));
        Assert.All(handler.Requests, request => Assert.Equal("demo-shop.myshopify.com", request.Host));
    }

    [Fact]
    public async Task FetchCatalog_Throttled_RetriesAfterWaitingAsync()
    {
        var clock = new FakeTimeProvider();
        int calls = 0;
        var handler = new FakeShopify(query =>
        {
            if (calls++ == 0)
            {
                return """{"errors":[{"message":"Throttled","extensions":{"code":"THROTTLED"}}]}""";
            }

            return query.Contains("locations(", StringComparison.Ordinal)
                ? """{"data":{"locations":{"nodes":[]}}}"""
                : """{"data":{"products":{"nodes":[]}}}""";
        });

        Task<Result<ShopifyCatalogSnapshot>> pending = CreateClient(handler, clock).FetchCatalogAsync(s_store, CancellationToken.None);
        while (!pending.IsCompleted)
        {
            clock.Advance(TimeSpan.FromSeconds(5));
            await Task.Yield();
        }

        Assert.True((await pending).IsSuccess);
        Assert.True(calls >= 3);
    }

    [Fact]
    public async Task FetchCatalog_Unauthorized_FailsWithoutLeakingTokenAsync()
    {
        var handler = new FakeShopify(_ => "{}", HttpStatusCode.Unauthorized);

        Result<ShopifyCatalogSnapshot> result = await CreateClient(handler).FetchCatalogAsync(s_store, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.ShopifySyncFailed, result.Error.Code);
        Assert.DoesNotContain(Token, result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("evil.example.com")]
    [InlineData("demo-shop.myshopify.com.evil.com")]
    [InlineData("demo shop")]
    public async Task FetchCatalog_NonShopifyHost_IsRejectedBeforeAnyRequestAsync(string account)
    {
        var handler = new FakeShopify(_ => "{}");

        Result<ShopifyCatalogSnapshot> result = await CreateClient(handler)
            .FetchCatalogAsync(s_store with { Account = account }, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ReadAvailable_PaginatesItemLocationsAsync()
    {
        var handler = new FakeShopify(body => HandlerCursor(body) is null
            ? """{"data":{"inventoryItem":{"inventoryLevels":{"nodes":[{"location":{"id":"gid://shopify/Location/1","name":"One"},"quantities":[{"name":"available","quantity":3},{"name":"committed","quantity":1},{"name":"on_hand","quantity":4}]}],"pageInfo":{"hasNextPage":true,"endCursor":"c1"}}}}}"""
            : """{"data":{"inventoryItem":{"inventoryLevels":{"nodes":[{"location":{"id":"gid://shopify/Location/2","name":"Two"},"quantities":[{"name":"available","quantity":0}]}],"pageInfo":{"hasNextPage":false,"endCursor":null}}}}}""");

        Result<IReadOnlyList<ShopifyInventoryAtLocation>> result =
            await CreateClient(handler).ReadAvailableAsync(s_store, "gid://shopify/InventoryItem/1", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal([3, 0], result.Value.Select(level => level.Available));
        Assert.Equal(((int?)1, (int?)4), (result.Value[0].Committed, result.Value[0].OnHand));
        Assert.Equal(((int?)null, (int?)null), (result.Value[1].Committed, result.Value[1].OnHand));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task ReadAvailable_MissingQuantity_FailsInsteadOfAssumingZeroAsync()
    {
        var handler = new FakeShopify(_ => """{"data":{"inventoryItem":{"inventoryLevels":{"nodes":[{"location":{"id":"x","name":"One"},"quantities":[]}],"pageInfo":{"hasNextPage":false}}}}}""");

        var result = await CreateClient(handler).ReadAvailableAsync(s_store, "item", CancellationToken.None);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task SetAvailable_SendsCompareAndIdempotencyKeyAsync()
    {
        var handler = new FakeShopify(_ => """{"data":{"inventorySetQuantities":{"userErrors":[]}}}""");
        var store = s_store with { ApiVersion = "2026-04" };

        Result result = await CreateClient(handler).SetAvailableAsync(store, "item", "location", 4, 7, "request-key", CancellationToken.None);

        Assert.True(result.IsSuccess);
        using JsonDocument document = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        JsonElement variables = document.RootElement.GetProperty("variables");
        Assert.Equal("request-key", variables.GetProperty("key").GetString());
        JsonElement quantity = variables.GetProperty("input").GetProperty("quantities")[0];
        Assert.Equal(4, quantity.GetProperty("changeFromQuantity").GetInt32());
        Assert.Equal(7, quantity.GetProperty("quantity").GetInt32());
        Assert.Contains("@idempotent", document.RootElement.GetProperty("query").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetAvailable_StaleQuantity_DoesNotClaimSuccessAsync()
    {
        var handler = new FakeShopify(_ => """{"data":{"inventorySetQuantities":{"userErrors":[{"code":"CHANGE_FROM_QUANTITY_STALE","message":"stale"}]}}}""");
        Result result = await CreateClient(handler).SetAvailableAsync(s_store with { ApiVersion = "2026-04" }, "item", "location", 4, 7, "key", CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
    }

    [Fact]
    public async Task SetAvailable_LegacyApiVersion_UsesSupportedWriteVersionAsync()
    {
        var handler = new FakeShopify(_ => """{"data":{"inventorySetQuantities":{"userErrors":[]}}}""");
        Result result = await CreateClient(handler).SetAvailableAsync(s_store, "item", "location", 4, 7, "key", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Contains("/admin/api/2026-04/", Assert.Single(handler.Requests).Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetAvailable_UnreadableSuccess_DoesNotClaimUpdateSucceededAsync()
    {
        var handler = new FakeShopify(_ => """{"data":{"inventorySetQuantities":null}}""");
        Result result = await CreateClient(handler).SetAvailableAsync(s_store with { ApiVersion = "2026-04" }, "item", "location", 4, 7, "key", CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains("Check Shopify", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindOrders_ReadsLinesAndSendsTheSearchAsTheOnlyVariableAsync()
    {
        var handler = new FakeShopify(_ => """{"data":{"orders":{"nodes":[{"id":"gid://shopify/Order/1","name":"#HEY5K394NB","cancelledAt":null,"updatedAt":"2026-12-09T10:00:00Z","lineItems":{"pageInfo":{"hasNextPage":false},"nodes":[{"unfulfilledQuantity":2,"currentQuantity":3,"variant":{"id":"gid://shopify/ProductVariant/7"}},{"unfulfilledQuantity":1,"currentQuantity":1,"variant":null}]}}]}}}""");
        var search = new PenguinPlank.Application.Fulfillment.ShopifyOrderSearch("name:HEY5K394NB OR name:#HEY5K394NB", null, "HEY5K394NB");

        var result = await CreateClient(handler).FindAsync(s_store, search, CancellationToken.None);

        Assert.True(result.IsSuccess);
        var order = Assert.Single(result.Value);
        Assert.Equal(("gid://shopify/Order/1", "#HEY5K394NB", false), (order.Id, order.Name, order.IsCancelled));
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero), order.UpdatedAtUtc);
        Assert.Equal(
            [new PenguinPlank.Application.Fulfillment.ShopifyOrderLineRead("gid://shopify/ProductVariant/7", 2, 3), new PenguinPlank.Application.Fulfillment.ShopifyOrderLineRead(null, 1, 1)],
            order.Lines);
        using JsonDocument body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        JsonElement variables = body.RootElement.GetProperty("variables");
        Assert.Equal("name:HEY5K394NB OR name:#HEY5K394NB", variables.GetProperty("query").GetString());
        Assert.False(variables.TryGetProperty("cursor", out _));
    }

    [Fact]
    public async Task FindOrders_CancelledOrder_IsMarkedCancelledAsync()
    {
        var handler = new FakeShopify(_ => """{"data":{"orders":{"nodes":[{"id":"gid://shopify/Order/1","name":"#1","cancelledAt":"2026-12-08T10:00:00Z","updatedAt":"2026-12-08T10:00:00Z","lineItems":{"pageInfo":{"hasNextPage":false},"nodes":[]}}]}}}""");

        var result = await CreateClient(handler).FindAsync(s_store, new("name:1 OR name:#1", null, "1"), CancellationToken.None);

        Assert.True(Assert.Single(result.Value).IsCancelled);
    }

    [Fact]
    public async Task FindOrders_MissingReadOrdersScope_NamesThePermissionAsync()
    {
        var handler = new FakeShopify(_ => """{"errors":[{"message":"Access denied for orders field. Required access: `read_orders` access scope.","extensions":{"code":"ACCESS_DENIED"}}]}""");

        var result = await CreateClient(handler).FindAsync(s_store, new("name:1 OR name:#1", null, "1"), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.ShopifySyncFailed, result.Error.Code);
        Assert.Contains("read_orders", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindOrders_AccessDenied_ForgetsTheTokenSoANewOneIsRequestedAsync()
    {
        var tokens = new FixedTokenProvider();
        var handler = new FakeShopify(_ => """{"errors":[{"message":"Access denied","extensions":{"code":"ACCESS_DENIED"}}]}""");

        await CreateClient(handler, tokens: tokens).FindAsync(s_store, new("name:1 OR name:#1", null, "1"), CancellationToken.None);

        Assert.Equal([("demo-shop.myshopify.com", "main")], tokens.Forgotten);
    }

    [Fact]
    public async Task FindOrders_Forbidden_NamesThePermissionAsync()
    {
        var handler = new FakeShopify(_ => "{}", HttpStatusCode.Forbidden);

        var result = await CreateClient(handler).FindAsync(s_store, new("name:1 OR name:#1", null, "1"), CancellationToken.None);

        Assert.Contains("read_orders", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindOrders_MoreLinesThanOnePage_FailsInsteadOfCountingPartlyAsync()
    {
        var handler = new FakeShopify(_ => """{"data":{"orders":{"nodes":[{"id":"gid://shopify/Order/1","name":"#1","cancelledAt":null,"updatedAt":"2026-12-09T10:00:00Z","lineItems":{"pageInfo":{"hasNextPage":true},"nodes":[]}}]}}}""");

        var result = await CreateClient(handler).FindAsync(s_store, new("name:1 OR name:#1", null, "1"), CancellationToken.None);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task FindOrders_LineWithoutQuantities_FailsAsync()
    {
        var handler = new FakeShopify(_ => """{"data":{"orders":{"nodes":[{"id":"gid://shopify/Order/1","name":"#1","cancelledAt":null,"updatedAt":"2026-12-09T10:00:00Z","lineItems":{"pageInfo":{"hasNextPage":false},"nodes":[{"variant":{"id":"v"}}]}}]}}}""");

        var result = await CreateClient(handler).FindAsync(s_store, new("name:1 OR name:#1", null, "1"), CancellationToken.None);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public void CatalogCsv_UsesTheImportFlowVariantKey()
    {
        var variant = new ShopifyVariant("v1", "SKU-1", null, "10.00", ["M"], "i1");
        var product = new ShopifyProduct("p1", "shirt", "Shirt", null, "Apparel", "ACTIVE", ["Size"], [variant]);

        string csv = Encoding.UTF8.GetString(ShopifyCatalogCsvBuilder.Build([product]));

        Assert.StartsWith("Handle,Title,", csv, StringComparison.Ordinal);
        Assert.Contains("shirt,Shirt,", csv, StringComparison.Ordinal);
        Assert.Contains("SKU-1", csv, StringComparison.Ordinal);
        Assert.Equal(ShopifyCatalogCsvBuilder.VariantKey(product, variant), ShopifyCatalogCsvBuilder.VariantKey(product, variant));
    }

    private static string? HandlerCursor(string query) => query.Contains("\"cursor\":\"c1\"", StringComparison.Ordinal) ? "c1" : null;

    private static ShopifyGraphQlClient CreateClient(FakeShopify handler, TimeProvider? clock = null, FixedTokenProvider? tokens = null)
    {
        return new ShopifyGraphQlClient(
            new HttpClient(handler),
            tokens ?? new FixedTokenProvider(),
            Options.Create(new ShopifyAdminOptions { MaxThrottleRetries = 2 }),
            clock ?? TimeProvider.System);
    }

    private sealed class FixedTokenProvider : IShopifyAccessTokenProvider
    {
        public List<(string Host, string Reference)> Forgotten { get; } = [];

        public Task<Result<string>> GetAccessTokenAsync(string shopHost, string credentialReference, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(Token));

        public void Forget(string shopHost, string credentialReference) => Forgotten.Add((shopHost, credentialReference));
    }

    private sealed record Seen(string Host, string Path, string? Token, string Body);

    private sealed class FakeShopify(Func<string, string> respond, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Add(new Seen(request.RequestUri!.Host, request.RequestUri.AbsolutePath, request.Headers.TryGetValues("X-Shopify-Access-Token", out IEnumerable<string>? values) ? values.Single() : null, body));
            return new HttpResponseMessage(status) { Content = new StringContent(respond(body), Encoding.UTF8, "application/json") };
        }
    }
}
