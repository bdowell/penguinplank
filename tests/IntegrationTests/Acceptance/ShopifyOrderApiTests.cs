using System.Net;
using System.Net.Http.Json;
using PenguinPlank.Contracts.Fulfillment;

namespace IntegrationTests.Acceptance;

/// <summary>The Shopify order snapshot endpoints are Owner only, need If-Match to change anything and never accept Staff.</summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ShopifyOrderApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string BasePath = "/api/v1/fulfillment/shopify-orders";
    private readonly AcceptanceApiFactory _factory;

    public ShopifyOrderApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Planning_AsOwner_ReturnsTheSnapshotAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await owner.GetAsync(BasePath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        ShopifyOrdersResponse? body = await response.Content.ReadFromJsonAsync<ShopifyOrdersResponse>(AcceptanceApiSession.Json);
        Assert.NotNull(body);
        Assert.NotNull(body.Orders);
    }

    [Fact]
    public async Task Endpoints_AsStaff_AreForbiddenAsync()
    {
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);

        using HttpResponseMessage read = await staff.GetAsync(BasePath);
        using var refresh = new HttpRequestMessage(HttpMethod.Post, BasePath + "/refresh");
        refresh.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(staff));
        using HttpResponseMessage refreshed = await staff.SendAsync(refresh);

        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refreshed.StatusCode);
    }

    [Fact]
    public async Task ShipBy_WithoutIfMatch_IsRejectedAndUnknownOrderIsNotFoundAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        string csrf = await AcceptanceApiSession.FetchCsrfTokenAsync(owner);
        string path = $"{BasePath}/{Guid.NewGuid():D}/ship-by";

        using var missing = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(new SetShopifyOrderShipByContract(new DateOnly(2026, 12, 20))) };
        missing.Headers.Add("X-CSRF-TOKEN", csrf);
        using HttpResponseMessage noVersion = await owner.SendAsync(missing);

        using var unknown = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(new SetShopifyOrderShipByContract(new DateOnly(2026, 12, 20))) };
        unknown.Headers.Add("X-CSRF-TOKEN", csrf);
        unknown.Headers.TryAddWithoutValidation("If-Match", "\"AAAAAAAAB9E=\"");
        using HttpResponseMessage notFound = await owner.SendAsync(unknown);

        Assert.Equal(HttpStatusCode.BadRequest, noVersion.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
    }
}
