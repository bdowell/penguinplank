using System.Net;
using System.Text.Json;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of <c>GET /api/v1/inventory/lookup</c> over the real HTTP pipeline and an isolated SQL
/// Server database (requirements 11.1 to 11.4, 11.6, 11.7).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ItemLookupApiTests
{
    private readonly AcceptanceApiFactory _factory;

    public ItemLookupApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetLookup_Sku_ReturnsOnHandByLocationWithoutCostAsync()
    {
        using HttpClient staff = await AuthenticateStaffAsync();
        Seeded item = await SeedAsync(quantity: 4);

        using HttpResponseMessage response = await staff.GetAsync(LookupUri(item.Sku));
        string raw = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = JsonDocument.Parse(raw).RootElement;
        Assert.True(body.GetProperty("found").GetBoolean());
        Assert.Equal("Sku", body.GetProperty("matchKind").GetString());
        Assert.Equal(item.VariantId, body.GetProperty("variantId").GetGuid());
        Assert.False(body.GetProperty("isArchived").GetBoolean());
        JsonElement onHand = body.GetProperty("onHand");
        Assert.Equal(1, onHand.GetArrayLength());
        Assert.Equal(item.LocationId, onHand[0].GetProperty("locationId").GetGuid());
        Assert.Equal(4, onHand[0].GetProperty("quantity").GetInt32());
        Assert.DoesNotContain("cost", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("7.77", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetLookup_Barcode_MatchesVariantAsync()
    {
        using HttpClient staff = await AuthenticateStaffAsync();
        Seeded item = await SeedAsync(quantity: 2);

        JsonElement body = await GetJsonAsync(staff, LookupUri(item.Barcode));

        Assert.True(body.GetProperty("found").GetBoolean());
        Assert.Equal("Barcode", body.GetProperty("matchKind").GetString());
        Assert.Equal(item.VariantId, body.GetProperty("variantId").GetGuid());
    }

    [Fact]
    public async Task GetLookup_PieceCode_ReturnsPieceAtItsLocationAsync()
    {
        using HttpClient staff = await AuthenticateStaffAsync();
        Seeded item = await SeedAsync(quantity: 1, withPiece: true);

        JsonElement body = await GetJsonAsync(staff, LookupUri(item.PieceCode!));

        Assert.Equal("PieceCode", body.GetProperty("matchKind").GetString());
        Assert.Equal(item.PieceId, body.GetProperty("pieceId").GetGuid());
        Assert.Equal(item.VariantId, body.GetProperty("variantId").GetGuid());
        JsonElement onHand = body.GetProperty("onHand");
        Assert.Equal(1, onHand.GetArrayLength());
        Assert.Equal(item.LocationId, onHand[0].GetProperty("locationId").GetGuid());
        Assert.Equal(1, onHand[0].GetProperty("quantity").GetInt32());
    }

    [Fact]
    public async Task GetLookup_LowerCaseCode_MatchesAsync()
    {
        using HttpClient staff = await AuthenticateStaffAsync();
        Seeded item = await SeedAsync(quantity: 1);

        JsonElement body = await GetJsonAsync(staff, LookupUri(item.Sku.ToLowerInvariant()));

        Assert.True(body.GetProperty("found").GetBoolean());
        Assert.Equal(item.VariantId, body.GetProperty("variantId").GetGuid());
    }

    [Fact]
    public async Task GetLookup_CodeEndingInCrLfAndPadding_MatchesAsync()
    {
        using HttpClient staff = await AuthenticateStaffAsync();
        Seeded item = await SeedAsync(quantity: 1);

        JsonElement body = await GetJsonAsync(staff, LookupUri($"  {item.Sku}\r\n"));

        Assert.True(body.GetProperty("found").GetBoolean());
        Assert.Equal(item.VariantId, body.GetProperty("variantId").GetGuid());
    }

    [Fact]
    public async Task GetLookup_ArchivedVariant_ReturnsRecordMarkedArchivedAsync()
    {
        using HttpClient staff = await AuthenticateStaffAsync();
        Seeded item = await SeedAsync(quantity: 3, variantActive: false);

        JsonElement body = await GetJsonAsync(staff, LookupUri(item.Sku));

        Assert.True(body.GetProperty("found").GetBoolean());
        Assert.True(body.GetProperty("isArchived").GetBoolean());
    }

    [Fact]
    public async Task GetLookup_ArchivedPiece_ReturnsRecordMarkedArchivedAsync()
    {
        using HttpClient staff = await AuthenticateStaffAsync();
        Seeded item = await SeedAsync(quantity: 1, withPiece: true, pieceActive: false);

        JsonElement body = await GetJsonAsync(staff, LookupUri(item.PieceCode!));

        Assert.True(body.GetProperty("isArchived").GetBoolean());
    }

    [Fact]
    public async Task GetLookup_UnknownCode_ReturnsNotFoundIndicationAndChangesNoRowsAsync()
    {
        using HttpClient staff = await AuthenticateStaffAsync();
        await SeedAsync(quantity: 1);
        RowCounts before = await CountRowsAsync();

        JsonElement body = await GetJsonAsync(staff, LookupUri($"NOPE-{Guid.NewGuid():N}"));

        Assert.False(body.GetProperty("found").GetBoolean());
        Assert.Equal(0, body.GetProperty("onHand").GetArrayLength());
        Assert.Equal(before, await CountRowsAsync());
    }

    [Fact]
    public async Task GetLookup_MatchedCode_CreatesNoSaleOrStockRecordsAsync()
    {
        using HttpClient staff = await AuthenticateStaffAsync();
        Seeded item = await SeedAsync(quantity: 5, withPiece: true);
        RowCounts before = await CountRowsAsync();

        await GetJsonAsync(staff, LookupUri(item.Sku));
        await GetJsonAsync(staff, LookupUri(item.PieceCode!));

        Assert.Equal(before, await CountRowsAsync());
    }

    [Fact]
    public async Task GetLookup_BlankCode_ReturnsBadRequestAsync()
    {
        using HttpClient staff = await AuthenticateStaffAsync();

        using HttpResponseMessage response = await staff.GetAsync("/api/v1/inventory/lookup?code=%0D%0A");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetLookup_Anonymous_IsRejectedAsync()
    {
        using HttpClient anonymous = _factory.CreateClient();

        using HttpResponseMessage response = await anonymous.GetAsync(LookupUri("ANY"));

        Assert.True(
            response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Redirect or HttpStatusCode.Found,
            $"Unexpected status {(int)response.StatusCode}.");
    }

    private static string LookupUri(string code) =>
        $"/api/v1/inventory/lookup?code={Uri.EscapeDataString(code)}";

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string uri)
    {
        using HttpResponseMessage response = await client.GetAsync(uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private Task<HttpClient> AuthenticateStaffAsync() =>
        AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            "Staff!Member#2025");

    private async Task<RowCounts> CountRowsAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        return new RowCounts(
            context.Sales.Count(),
            context.SaleLines.Count(),
            context.InventoryMovements.Count(),
            context.InventoryMovementLines.Count(),
            context.InventoryBalances.Count(),
            context.ProductVariants.Count(),
            context.ProductPieces.Count(),
            context.IdempotencyRecords.Count());
    }

    private async Task<Seeded> SeedAsync(
        int quantity,
        bool withPiece = false,
        bool variantActive = true,
        bool pieceActive = true)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var location = new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = $"LOC-{Guid.NewGuid():N}",
            Name = "Lookup location",
            Type = LocationType.Workshop,
        };
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = "Board",
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };
        string suffix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"SKU-{suffix}",
            Barcode = $"BAR-{suffix}",
            TrackingMode = withPiece ? TrackingMode.Serialized : TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = variantActive,
        };
        context.Locations.Add(location);
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        context.InventoryBalances.Add(new InventoryBalance
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            LocationId = location.Id,
            Quantity = quantity,
            UnitCost = 7.77m,
            TotalCost = 7.77m * quantity,
        });

        Guid? pieceId = null;
        string? pieceCode = null;
        if (withPiece)
        {
            pieceId = Guid.NewGuid();
            pieceCode = $"PC-{suffix}";
            context.ProductPieces.Add(new ProductPiece
            {
                Id = pieceId.Value,
                VariantId = variant.Id,
                PieceCode = pieceCode,
                CurrentLocationId = location.Id,
                ActiveFlag = pieceActive,
            });
        }

        await context.SaveChangesAsync();
        return new Seeded(location.Id, variant.Id, variant.Sku, variant.Barcode!, pieceId, pieceCode);
    }

    private sealed record Seeded(
        Guid LocationId,
        Guid VariantId,
        string Sku,
        string Barcode,
        Guid? PieceId,
        string? PieceCode);

    private sealed record RowCounts(
        int Sales,
        int SaleLines,
        int Movements,
        int MovementLines,
        int Balances,
        int Variants,
        int Pieces,
        int IdempotencyRecords);
}
