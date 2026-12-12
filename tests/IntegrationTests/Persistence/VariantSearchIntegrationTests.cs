using PenguinPlank.Application.Catalog;
using PenguinPlank.Application.Common;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Infrastructure.Catalog.Persistence;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// The variant list search matches part of a variant's SKU, its own name or its product's name, or its whole barcode.
/// </summary>
public sealed class VariantSearchIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public VariantSearchIntegrationTests(SqlServerDatabaseFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task ListVariantsAsync_SearchTerm_MatchesSkuVariantNameAndProductNameAsync()
    {
        string token = Guid.NewGuid().ToString("N")[..10];
        Guid bySku = Guid.NewGuid();
        Guid byVariantName = Guid.NewGuid();
        Guid byProductName = Guid.NewGuid();
        Guid unrelated = Guid.NewGuid();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            Guid skuProduct = AddProduct(context, "Plain board");
            Guid nameProduct = AddProduct(context, "Plain board");
            Guid productProduct = AddProduct(context, $"Crumb catcher {token}");
            Guid otherProduct = AddProduct(context, "Cheese board");
            AddVariant(context, bySku, skuProduct, $"SKU-{token}-A", null);
            AddVariant(context, byVariantName, nameProduct, $"OTHER-{Guid.NewGuid():N}", $"Large {token}");
            AddVariant(context, byProductName, productProduct, $"OTHER-{Guid.NewGuid():N}", null);
            AddVariant(context, unrelated, otherProduct, $"OTHER-{Guid.NewGuid():N}", "Small");
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        var reader = new EfCatalogReader(reading);

        Page<ProductVariantView> page = await reader.ListVariantsAsync(
            new CatalogQuery { SearchTerm = token, Page = new PageRequest(1, 50) }, CancellationToken.None);

        Assert.Equivalent(new[] { bySku, byVariantName, byProductName }, page.Items.Select(item => item.VariantId));
        Assert.DoesNotContain(page.Items, item => item.VariantId == unrelated);
    }

    [Fact]
    public async Task ListVariantsAsync_SearchTermMatchingNothing_ReturnsNoVariantsAsync()
    {
        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        var reader = new EfCatalogReader(reading);

        Page<ProductVariantView> page = await reader.ListVariantsAsync(
            new CatalogQuery { SearchTerm = $"nothing-{Guid.NewGuid():N}", Page = new PageRequest(1, 50) }, CancellationToken.None);

        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task ListVariantsAsync_SearchTermEqualToBarcode_ReturnsTheVariantAsync()
    {
        // "R" is not a hex digit, so no GUID-based SKU can contain the barcode.
        string barcode = $"BAR{Guid.NewGuid():N}"[..16];
        Guid scanned = Guid.NewGuid();

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            Guid product = AddProduct(context, "Plain board");
            AddVariant(context, scanned, product, $"OTHER-{Guid.NewGuid():N}", null, barcode);
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        var reader = new EfCatalogReader(reading);

        Page<ProductVariantView> page = await reader.ListVariantsAsync(
            new CatalogQuery { SearchTerm = $"  {barcode}  ", Page = new PageRequest(1, 50) }, CancellationToken.None);

        ProductVariantView match = Assert.Single(page.Items);
        Assert.Equal(scanned, match.VariantId);
    }

    [Fact]
    public async Task ListVariantsAsync_SearchTermIsBarcodePrefix_DoesNotMatchByBarcodeAsync()
    {
        // The SKU, variant name and product name do not contain the prefix, so only a barcode match could return it.
        string barcode = $"BAR{Guid.NewGuid():N}"[..16];
        string prefix = barcode[..10];
        Guid scanned = Guid.NewGuid();

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            Guid product = AddProduct(context, "Plain board");
            AddVariant(context, scanned, product, $"OTHER-{Guid.NewGuid():N}", "Large", barcode);
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        var reader = new EfCatalogReader(reading);

        Page<ProductVariantView> page = await reader.ListVariantsAsync(
            new CatalogQuery { SearchTerm = prefix, Page = new PageRequest(1, 50) }, CancellationToken.None);

        Assert.DoesNotContain(page.Items, item => item.VariantId == scanned);
    }

    private static Guid AddProduct(PenguinPlankDbContext context, string name)
    {
        Guid id = Guid.NewGuid();
        context.Products.Add(new Product { Id = id, Name = name });
        return id;
    }

    private static void AddVariant(
        PenguinPlankDbContext context,
        Guid id,
        Guid productId,
        string sku,
        string? name,
        string? barcode = null) =>
        context.ProductVariants.Add(new ProductVariant
        {
            Id = id,
            ProductId = productId,
            Sku = sku,
            Name = name,
            Barcode = barcode,
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
        });
}
