using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.ShopifySync;

namespace UnitTests.ShopifySync;

/// <summary>Access tokens come from client credentials (requested, cached and renewed) or from a fixed configured token.</summary>
public class ShopifyAccessTokenProviderTests
{
    private const string Host = "demo-shop.myshopify.com";
    private const string Secret = "shpss_super_secret";

    [Fact]
    public async Task GetAccessTokenAsync_ClientCredentials_RequestsATokenFromTheStoreAndReusesItAsync()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        var shopify = new TokenEndpoint(_ => """{"access_token":"shpat_first","scope":"read_orders","expires_in":86399}""");
        ConfigurationShopifyAccessTokenProvider provider = Create(shopify, clock, ("Shopify:ClientCredentials:main:ClientId", "client-1"), ("Shopify:ClientCredentials:main:ClientSecret", Secret));

        Result<string> first = await provider.GetAccessTokenAsync(Host, "main", CancellationToken.None);
        Result<string> second = await provider.GetAccessTokenAsync(Host, "main", CancellationToken.None);

        Assert.Equal(("shpat_first", "shpat_first"), (first.Value, second.Value));
        (Uri uri, string body) = Assert.Single(shopify.Requests);
        Assert.Equal($"https://{Host}/admin/oauth/access_token", uri.ToString());
        Assert.Contains("grant_type=client_credentials", body, StringComparison.Ordinal);
        Assert.Contains("client_id=client-1", body, StringComparison.Ordinal);
        Assert.Contains("client_secret=" + Secret, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAccessTokenAsync_NearExpiry_RequestsANewTokenAsync()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        int issued = 0;
        var shopify = new TokenEndpoint(_ => $$"""{"access_token":"shpat_{{++issued}}","expires_in":3600}""");
        ConfigurationShopifyAccessTokenProvider provider = Create(shopify, clock, ("Shopify:ClientCredentials:main:ClientId", "client-1"), ("Shopify:ClientCredentials:main:ClientSecret", Secret));

        await provider.GetAccessTokenAsync(Host, "main", CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(56));
        Result<string> renewed = await provider.GetAccessTokenAsync(Host, "main", CancellationToken.None);

        Assert.Equal("shpat_2", renewed.Value);
    }

    [Fact]
    public async Task Forget_DropsTheCachedTokenAsync()
    {
        int issued = 0;
        var shopify = new TokenEndpoint(_ => $$"""{"access_token":"shpat_{{++issued}}","expires_in":86399}""");
        ConfigurationShopifyAccessTokenProvider provider = Create(shopify, new FakeTimeProvider(), ("Shopify:ClientCredentials:main:ClientId", "client-1"), ("Shopify:ClientCredentials:main:ClientSecret", Secret));

        await provider.GetAccessTokenAsync(Host, "main", CancellationToken.None);
        provider.Forget(Host, "main");
        Result<string> again = await provider.GetAccessTokenAsync(Host, "main", CancellationToken.None);

        Assert.Equal("shpat_2", again.Value);
    }

    [Fact]
    public async Task GetAccessTokenAsync_RefusedCredentials_FailsWithoutTheSecretAsync()
    {
        var shopify = new TokenEndpoint(_ => """{"error":"invalid_client"}""", HttpStatusCode.BadRequest);
        ConfigurationShopifyAccessTokenProvider provider = Create(shopify, new FakeTimeProvider(), ("Shopify:ClientCredentials:main:ClientId", "client-1"), ("Shopify:ClientCredentials:main:ClientSecret", Secret));

        Result<string> result = await provider.GetAccessTokenAsync(Host, "main", CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.ShopifySyncFailed, result.Error.Code);
        Assert.DoesNotContain(Secret, result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAccessTokenAsync_NonShopifyHost_NeverSendsTheSecretAsync()
    {
        var shopify = new TokenEndpoint(_ => """{"access_token":"x"}""");
        ConfigurationShopifyAccessTokenProvider provider = Create(shopify, new FakeTimeProvider(), ("Shopify:ClientCredentials:main:ClientId", "client-1"), ("Shopify:ClientCredentials:main:ClientSecret", Secret));

        Result<string> result = await provider.GetAccessTokenAsync("demo-shop.myshopify.com.evil.com", "main", CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Empty(shopify.Requests);
    }

    [Fact]
    public async Task GetAccessTokenAsync_FixedToken_IsUsedWithoutARequestAsync()
    {
        var shopify = new TokenEndpoint(_ => "{}");
        ConfigurationShopifyAccessTokenProvider provider = Create(shopify, new FakeTimeProvider(), ("Shopify:AccessTokens:main", "shpat_fixed"));

        Result<string> result = await provider.GetAccessTokenAsync(Host, "main", CancellationToken.None);

        Assert.Equal("shpat_fixed", result.Value);
        Assert.Empty(shopify.Requests);
    }

    [Fact]
    public async Task GetAccessTokenAsync_NothingConfigured_FailsAsync()
    {
        ConfigurationShopifyAccessTokenProvider provider = Create(new TokenEndpoint(_ => "{}"), new FakeTimeProvider());

        Result<string> result = await provider.GetAccessTokenAsync(Host, "main", CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(86399L, 86399 - 300)]
    [InlineData(null, 3600 - 300)]
    [InlineData(300L, 150)]
    public void RenewAt_RenewsBeforeExpiry(long? expiresIn, int expectedSeconds)
    {
        var issued = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(issued.AddSeconds(expectedSeconds), ShopifyAccessTokenCache.RenewAt(issued, expiresIn));
    }

    private static ConfigurationShopifyAccessTokenProvider Create(TokenEndpoint endpoint, TimeProvider clock, params (string Key, string Value)[] settings)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
            .Build();
        return new ConfigurationShopifyAccessTokenProvider(new HttpClient(endpoint, disposeHandler: false), configuration, new ShopifyAccessTokenCache(clock));
    }

    private sealed class TokenEndpoint(Func<string, string> respond, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<(Uri Uri, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.RequestUri!, body));
            return new HttpResponseMessage(status) { Content = new StringContent(respond(body), Encoding.UTF8, "application/json") };
        }
    }
}
