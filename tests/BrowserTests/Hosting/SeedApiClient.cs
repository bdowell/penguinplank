using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace BrowserTests.Hosting;

/// <summary>
/// Arranges and inspects server state through the real HTTP API, outside the browser under test.
/// It signs in as the first Owner through the genuine bootstrap, CSRF, and login endpoints (the
/// same flow the integration suite uses), then creates the Staff accounts, products, and variants
/// a scenario needs and reads a variant back so a test can assert what is actually persisted.
/// </summary>
/// <remarks>
/// The Web client has no create screens in Phase A, so creation is arranged here; every edit the
/// tests care about is made through the browser UI.
/// </remarks>
public sealed class SeedApiClient : IDisposable
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";
    private const string IdempotencyHeaderName = "Idempotency-Key";

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client;

    private SeedApiClient(HttpClient client)
    {
        _client = client;
    }

    /// <summary>Provisions the first Owner (idempotent) and returns a client signed in as that Owner.</summary>
    /// <param name="factory">The running API host.</param>
    /// <returns>An authenticated seed client.</returns>
    public static async Task<SeedApiClient> SignInOwnerAsync(BrowserApiFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            // https so the hardened (Secure) session cookie is accepted and re-sent by the cookie jar.
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        try
        {
            using HttpRequestMessage bootstrap = new(HttpMethod.Post, "/api/v1/owner-bootstrap");
            bootstrap.Headers.Add(CsrfHeaderName, await FetchCsrfTokenAsync(client));
            await SendExpectingSuccessAsync(client, bootstrap, "owner bootstrap");

            using HttpRequestMessage login = new(HttpMethod.Post, "/api/v1/auth/login")
            {
                Content = JsonContent.Create(new
                {
                    email = BrowserApiFactory.OwnerEmail,
                    password = BrowserApiFactory.OwnerPassword,
                }),
            };
            login.Headers.Add(CsrfHeaderName, await FetchCsrfTokenAsync(client));
            await SendExpectingSuccessAsync(client, login, "owner login");
        }
        catch
        {
            client.Dispose();
            throw;
        }

        return new SeedApiClient(client);
    }

    /// <summary>Creates a Staff account through the Owner-only users endpoint.</summary>
    /// <param name="email">The new account's email.</param>
    /// <param name="password">The new account's password (must satisfy the Identity policy).</param>
    /// <returns>A task that completes when the account exists.</returns>
    public async Task CreateStaffAsync(string email, string password)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/users")
        {
            Content = JsonContent.Create(new { email, password, role = "Staff" }),
        };
        request.Headers.Add(CsrfHeaderName, await FetchCsrfTokenAsync(_client));
        await SendExpectingSuccessAsync(_client, request, "create staff user");
    }

    /// <summary>Creates a product.</summary>
    /// <param name="name">The product name.</param>
    /// <returns>The new product's id.</returns>
    public async Task<Guid> CreateProductAsync(string name)
    {
        return await PostCreateAsync("/api/v1/products", new CreateProductContract { Name = name }, "create product");
    }

    /// <summary>Creates a quantity-tracked variant with a retail price under a product.</summary>
    /// <param name="productId">The owning product.</param>
    /// <param name="sku">The unique SKU.</param>
    /// <returns>The new variant's id.</returns>
    public async Task<Guid> CreateVariantAsync(Guid productId, string sku)
    {
        CreateVariantContract contract = new()
        {
            ProductId = productId,
            Sku = sku,
            TrackingMode = "Quantity",
            UnitOfMeasure = "each",
            RetailPrice = 49.99m,
        };

        return await PostCreateAsync("/api/v1/variants", contract, "create variant");
    }


    /// <summary>Creates a serialized variant, the only kind that can hold individual pieces.</summary>
    /// <param name="productId">The owning product.</param>
    /// <param name="sku">The unique SKU.</param>
    /// <returns>The new variant's id.</returns>
    public async Task<Guid> CreateSerializedVariantAsync(Guid productId, string sku)
    {
        CreateVariantContract contract = new()
        {
            ProductId = productId,
            Sku = sku,
            TrackingMode = "Serialized",
            UnitOfMeasure = "each",
            RetailPrice = 249.00m,
        };

        return await PostCreateAsync("/api/v1/variants", contract, "create serialized variant");
    }

    /// <summary>Creates a piece under a serialized variant.</summary>
    /// <param name="variantId">The owning serialized variant.</param>
    /// <param name="pieceCode">The unique piece code.</param>
    /// <returns>The new piece's id.</returns>
    public async Task<Guid> CreatePieceAsync(Guid variantId, string pieceCode)
    {
        return await PostCreateAsync(
            "/api/v1/pieces",
            new CreatePieceContract { VariantId = variantId, PieceCode = pieceCode },
            "create piece");
    }

    /// <summary>Reads a product as the signed-in Owner.</summary>
    /// <param name="productId">The product to read.</param>
    /// <returns>The persisted product.</returns>
    public Task<ProductResponse> GetProductAsync(Guid productId) =>
        GetAsync<ProductResponse>($"/api/v1/products/{productId}", "read product");

    /// <summary>Reads a piece as the signed-in Owner.</summary>
    /// <param name="pieceId">The piece to read.</param>
    /// <returns>The persisted piece.</returns>
    public Task<PieceResponse> GetPieceAsync(Guid pieceId) =>
        GetAsync<PieceResponse>($"/api/v1/pieces/{pieceId}", "read piece");

    /// <summary>Reads a variant as the signed-in Owner.</summary>
    /// <param name="variantId">The variant to read.</param>
    /// <returns>The persisted variant.</returns>
    public async Task<VariantResponse> GetVariantAsync(Guid variantId)
    {
        using HttpResponseMessage response = await _client.GetAsync($"/api/v1/variants/{variantId}");
        await EnsureSuccessAsync(response, "read variant");

        return await response.Content.ReadFromJsonAsync<VariantResponse>(s_json)
            ?? throw new InvalidOperationException("The variant response was empty.");
    }

    /// <summary>Reads an Event as the signed-in Owner.</summary>
    /// <param name="eventId">The Event to read.</param>
    /// <returns>The persisted Event.</returns>
    public Task<PenguinPlank.Contracts.Markets.EventResponse> GetEventAsync(Guid eventId) =>
        GetAsync<PenguinPlank.Contracts.Markets.EventResponse>($"/api/v1/events/{eventId}", "read event");

    private async Task<TResponse> GetAsync<TResponse>(string path, string step)
    {
        using HttpResponseMessage response = await _client.GetAsync(path);
        await EnsureSuccessAsync(response, step);

        return await response.Content.ReadFromJsonAsync<TResponse>(s_json)
            ?? throw new InvalidOperationException($"The {step} response was empty.");
    }

    /// <summary>Creates a planned Event (which also creates its Event Location) through the Owner-only endpoint.</summary>
    /// <param name="name">The Event name.</param>
    /// <returns>The new Event's id.</returns>
    public async Task<Guid> CreateEventAsync(string name)
    {
        EventContract contract = new()
        {
            Name = name,
            Venue = "Pier 39",
            Timezone = "America/Los_Angeles",
            Start = new DateTime(2031, 6, 7, 9, 0, 0, DateTimeKind.Unspecified),
            End = new DateTime(2031, 6, 7, 17, 0, 0, DateTimeKind.Unspecified),
        };
        return await PostCreateAsync("/api/v1/events", contract, "create event");
    }

    /// <summary>Receives stock of a variant into the seeded Workshop Location.</summary>
    /// <param name="variantId">The variant to receive.</param>
    /// <param name="quantity">The quantity to receive.</param>
    /// <returns>A task that completes when the receipt is recorded.</returns>
    public async Task ReceiveWorkshopStockAsync(Guid variantId, int quantity)
    {
        ReceiveStockContract contract = new()
        {
            LocationId = PhaseBReferenceData.WorkshopLocationId,
            Lines = [new StockLineContract { VariantId = variantId, Quantity = quantity }],
            Reason = "Browser test receipt",
        };
        await PostAsync("/api/v1/inventory/receipts", contract, "receive stock");
    }

    /// <summary>Creates a packing template holding one Product line and one Consumable line.</summary>
    /// <param name="name">The template name.</param>
    /// <param name="variantId">The variant of the Product line.</param>
    /// <param name="productQuantity">The planned quantity of the Product line.</param>
    /// <param name="consumableName">The display name of the Consumable line.</param>
    /// <returns>The new template's id.</returns>
    public async Task<Guid> CreatePackingTemplateAsync(
        string name,
        Guid variantId,
        int productQuantity,
        string consumableName)
    {
        PackingTemplateContract contract = new()
        {
            Name = name,
            Items =
            [
                new PackingTemplateItemContract { Kind = "Product", ReferenceId = variantId, PlannedQuantity = productQuantity },
                new PackingTemplateItemContract { Kind = "Consumable", DisplayName = consumableName, PlannedQuantity = 10 },
            ],
        };
        return await PostCreateAsync("/api/v1/packing-templates", contract, "create packing template");
    }

    /// <summary>Reserves stock of a variant for an Event.</summary>
    /// <param name="eventId">The Event receiving the allocation.</param>
    /// <param name="variantId">The variant to reserve.</param>
    /// <param name="quantity">The quantity to reserve.</param>
    /// <returns>A task that completes when the allocation exists.</returns>
    public async Task AllocateAsync(Guid eventId, Guid variantId, int quantity)
    {
        CreateAllocationContract contract = new() { VariantId = variantId, Quantity = quantity };
        await PostAsync($"/api/v1/events/{eventId}/allocations", contract, "allocate stock");
    }

    /// <summary>Copies a packing template into an Event's packing checklist.</summary>
    /// <param name="eventId">The Event to plan.</param>
    /// <param name="templateId">The template to copy.</param>
    /// <returns>A task that completes when the packing plan exists.</returns>
    public async Task CreatePackingPlanAsync(Guid eventId, Guid templateId)
    {
        CreatePackingPlanContract contract = new() { TemplateId = templateId };
        await PostAsync($"/api/v1/events/{eventId}/packing-plan", contract, "create packing plan");
    }

    /// <summary>Reads the on-hand quantity of a variant at a Location (zero when no balance row exists).</summary>
    /// <param name="variantId">The variant to read.</param>
    /// <param name="locationId">The Location to read.</param>
    /// <returns>The persisted on-hand quantity.</returns>
    public async Task<int> GetBalanceQuantityAsync(Guid variantId, Guid locationId)
    {
        PagedResponse<InventoryBalanceResponse> page = await GetAsync<PagedResponse<InventoryBalanceResponse>>(
            $"/api/v1/inventory/balances?variantId={variantId}&locationId={locationId}",
            "read balance");
        return page.Items.Sum(balance => balance.Quantity);
    }

    /// <summary>Reads a Sale as the signed-in Owner.</summary>
    /// <param name="saleId">The Sale to read.</param>
    /// <returns>The persisted Sale.</returns>
    public Task<SaleResponse> GetSaleAsync(Guid saleId) =>
        GetAsync<SaleResponse>($"/api/v1/sales/{saleId}", "read sale");

    /// <summary>Reads an Event's packing checklist items as the signed-in Owner.</summary>
    /// <param name="eventId">The Event to read.</param>
    /// <returns>The persisted checklist items grouped by kind.</returns>
    public Task<EventPackingItemsResponse> GetPackingItemsAsync(Guid eventId) =>
        GetAsync<EventPackingItemsResponse>($"/api/v1/events/{eventId}/packing-items", "read packing items");

    /// <inheritdoc />
    public void Dispose()
    {
        _client.Dispose();
    }

    private async Task PostAsync<TContract>(string path, TContract contract, string step)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(contract, options: s_json),
        };
        request.Headers.Add(CsrfHeaderName, await FetchCsrfTokenAsync(_client));
        request.Headers.Add(IdempotencyHeaderName, Guid.NewGuid().ToString());
        await SendExpectingSuccessAsync(_client, request, step);
    }

    private async Task<Guid> PostCreateAsync<TContract>(string path, TContract contract, string step)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(contract, options: s_json),
        };
        request.Headers.Add(CsrfHeaderName, await FetchCsrfTokenAsync(_client));
        request.Headers.Add(IdempotencyHeaderName, Guid.NewGuid().ToString());

        using HttpResponseMessage response = await _client.SendAsync(request);
        await EnsureSuccessAsync(response, step);

        await using Stream body = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(body);
        return document.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<string> FetchCsrfTokenAsync(HttpClient client)
    {
        using HttpResponseMessage response = await client.GetAsync("/api/v1/auth/csrf");
        await EnsureSuccessAsync(response, "csrf token");

        await using Stream body = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(body);
        return document.RootElement.GetProperty("requestToken").GetString()
            ?? throw new InvalidOperationException("The CSRF endpoint returned no request token.");
    }

    private static async Task SendExpectingSuccessAsync(HttpClient client, HttpRequestMessage request, string step)
    {
        using HttpResponseMessage response = await client.SendAsync(request);
        await EnsureSuccessAsync(response, step);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, string step)
    {
        if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created or HttpStatusCode.NoContent)
        {
            return;
        }

        string body = await response.Content.ReadAsStringAsync();
        throw new InvalidOperationException(
            $"The arrange step '{step}' failed with {(int)response.StatusCode} {response.StatusCode}: {body}");
    }
}
