using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of the <c>/api/v1/inventory</c> endpoints over the real HTTP pipeline and an isolated SQL
/// Server database: the Owner-only adjustment policy, the required idempotency key, replay of a retry, the
/// balance ETag, and the Staff cost exclusion (requirements 2.7, 2.11, 2.12, 2.14, 15.1, 15.7).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class InventoryStockApiTests
{
    private const string Password = "Staff!Member#2025";

    private readonly AcceptanceApiFactory _factory;

    public InventoryStockApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostReceipt_RetryWithSameKey_ReturnsSameMovementAndAppliesStockOnceAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid locationId, Guid variantId) = await SeedAsync();
        string key = Guid.NewGuid().ToString();
        object body = ReceiptBody(locationId, variantId, 5);

        using HttpResponseMessage first = await PostAsync(owner, "/api/v1/inventory/receipts", body, key);
        using HttpResponseMessage retry = await PostAsync(owner, "/api/v1/inventory/receipts", body, key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Guid firstId = (await ReadJsonAsync(first)).GetProperty("movementId").GetGuid();
        Guid retryId = (await ReadJsonAsync(retry)).GetProperty("movementId").GetGuid();
        Assert.Equal(firstId, retryId);

        JsonElement balances = await GetJsonAsync(
            owner,
            $"/api/v1/inventory/balances?variantId={variantId}&locationId={locationId}");
        Assert.Equal(1, balances.GetProperty("items").GetArrayLength());
        Assert.Equal(5, balances.GetProperty("items")[0].GetProperty("quantity").GetInt32());
    }

    [Fact]
    public async Task PostReceipt_SameKeyChangedBody_ReturnsConflictAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid locationId, Guid variantId) = await SeedAsync();
        string key = Guid.NewGuid().ToString();
        using HttpResponseMessage first = await PostAsync(owner, "/api/v1/inventory/receipts", ReceiptBody(locationId, variantId, 5), key);

        using HttpResponseMessage conflict = await PostAsync(owner, "/api/v1/inventory/receipts", ReceiptBody(locationId, variantId, 9), key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task PostReceipt_MissingIdempotencyKey_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid locationId, Guid variantId) = await SeedAsync();

        using HttpResponseMessage response = await PostAsync(
            owner,
            "/api/v1/inventory/receipts",
            ReceiptBody(locationId, variantId, 1),
            idempotencyKey: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostReceipt_MissingCsrfToken_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid locationId, Guid variantId) = await SeedAsync();
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/inventory/receipts")
        {
            Content = JsonContent.Create(ReceiptBody(locationId, variantId, 1)),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        using HttpResponseMessage response = await owner.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostAdjustment_AsStaff_ReturnsForbiddenAndWritesNothingAsync()
    {
        (Guid locationId, Guid variantId) = await SeedAsync();
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, NewEmail(), Password);

        using HttpResponseMessage response = await PostAsync(
            staff,
            "/api/v1/inventory/adjustments",
            new { locationId, variantId, signedQuantity = 3, reason = "Recount" },
            Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(verify.InventoryBalances.Any(b => b.VariantId == variantId));
    }

    [Fact]
    public async Task PostAdjustment_AsOwnerWithReason_RecordsMovementAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid locationId, Guid variantId) = await SeedAsync();

        using HttpResponseMessage response = await PostAsync(
            owner,
            "/api/v1/inventory/adjustments",
            new { locationId, variantId, signedQuantity = 3, reason = "Recount" },
            Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        JsonElement movements = await GetJsonAsync(owner, $"/api/v1/inventory/movements?variantId={variantId}&movementType=Correction");
        Assert.Equal(1, movements.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task PostDamage_BodyNamesDonation_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid locationId, Guid variantId) = await SeedAsync();

        using HttpResponseMessage response = await PostAsync(
            owner,
            "/api/v1/inventory/damage",
            new
            {
                movementType = "Donation",
                sourceLocationId = locationId,
                lines = new[] { new { variantId, quantity = 1 } },
            },
            Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetBalances_AfterReceipt_ExposesETagHeaderAndBodyTokenAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid locationId, Guid variantId) = await SeedAsync();
        using HttpResponseMessage receipt = await PostAsync(owner, "/api/v1/inventory/receipts", ReceiptBody(locationId, variantId, 2), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);

        using HttpResponseMessage response = await owner.GetAsync(
            $"/api/v1/inventory/balances?variantId={variantId}&locationId={locationId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        JsonElement item = (await ReadJsonAsync(response)).GetProperty("items")[0];
        string token = item.GetProperty("eTag").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.Equal(token, response.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task GetBalancesAndMovements_AsStaff_OmitEveryCostFieldAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid locationId, Guid variantId) = await SeedAsync();
        using HttpResponseMessage receipt = await PostAsync(owner, "/api/v1/inventory/receipts", ReceiptBody(locationId, variantId, 2), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, NewEmail(), Password);

        string balances = await staff.GetStringAsync($"/api/v1/inventory/balances?variantId={variantId}");
        string movements = await staff.GetStringAsync($"/api/v1/inventory/movements?variantId={variantId}");

        Assert.Contains("\"quantity\"", balances, StringComparison.Ordinal);
        Assert.DoesNotContain("cost", balances, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"lines\"", movements, StringComparison.Ordinal);
        Assert.DoesNotContain("cost", movements, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DeleteBalance_AnyRoute_IsNotSupportedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        string csrf = await AcceptanceApiSession.FetchCsrfTokenAsync(owner);
        using HttpRequestMessage request = new(HttpMethod.Delete, $"/api/v1/inventory/balances/{Guid.NewGuid()}");
        request.Headers.Add("X-CSRF-TOKEN", csrf);

        using HttpResponseMessage response = await owner.SendAsync(request);

        Assert.True(
            response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
            $"Expected 404 or 405 but got {(int)response.StatusCode}.");
    }

    private static string NewEmail() => $"staff-{Guid.NewGuid():N}@penguinplank.test";

    private static object ReceiptBody(Guid locationId, Guid variantId, int quantity) =>
        new
        {
            locationId,
            lines = new[] { new { variantId, quantity } },
        };

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client,
        string uri,
        object body,
        string? idempotencyKey)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, uri)
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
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

    private async Task<(Guid LocationId, Guid VariantId)> SeedAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var location = new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = $"LOC-{Guid.NewGuid():N}",
            Name = "Test location",
            Type = LocationType.Workshop,
        };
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
            ActiveFlag = true,
        };
        context.Locations.Add(location);
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        await context.SaveChangesAsync();
        return (location.Id, variant.Id);
    }
}
