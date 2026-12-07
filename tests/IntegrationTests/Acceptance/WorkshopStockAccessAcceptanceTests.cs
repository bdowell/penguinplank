using System.Net;
using System.Net.Http.Json;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Acceptance;

/// <summary>
/// The catalog and sales screens are open to Staff, so Staff can read Shopify's counts and the Workshop Location those
/// screens use. Choosing the workshop's Shopify location stays Owner only.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class WorkshopStockAccessAcceptanceTests
{
    private const string Password = "Staff!Member#2025";
    private readonly AcceptanceApiFactory _factory;

    public WorkshopStockAccessAcceptanceTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ShopifyStock_AsStaff_IsReadableAsync()
    {
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);
        Guid variantId = Guid.NewGuid();

        using HttpResponseMessage response = await staff.GetAsync($"/api/v1/fulfillment/stock?variantIds={variantId:D}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        FulfillmentStockResponse? body = await response.Content.ReadFromJsonAsync<FulfillmentStockResponse>(AcceptanceApiSession.Json);
        FulfillmentStockItemResponse item = Assert.Single(body!.Items);
        Assert.Equal(variantId, item.VariantId);
        Assert.Null(item.AvailableQuantity);
    }

    [Fact]
    public async Task WorkshopLocation_AsStaff_ReturnsTheSeededWorkshopAsync()
    {
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);

        WorkshopLocationResponse? body = await staff.GetFromJsonAsync<WorkshopLocationResponse>("/api/v1/inventory/workshop-location", AcceptanceApiSession.Json);

        Assert.Equal(PhaseBReferenceData.WorkshopLocationId, body!.LocationId);
    }

    [Fact]
    public async Task WorkshopShopifyLocationChoice_AsStaff_IsForbiddenAsync()
    {
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);

        using HttpResponseMessage response = await staff.GetAsync("/api/v1/fulfillment/workshop-location");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
