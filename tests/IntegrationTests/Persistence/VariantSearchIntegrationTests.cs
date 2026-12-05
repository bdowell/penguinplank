using PenguinPlank.Application.Catalog;
using PenguinPlank.Application.Common;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Infrastructure.Catalog.Persistence;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>The variant list search matches a variant's SKU, its own name and its product's name.</summary>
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

    private static Guid AddProduct(PenguinPlankDbContext context, string name)
    {
        Guid id = Guid.NewGuid();
        context.Products.Add(new Product { Id = id, Name = name });
        return id;
    }

    private static void AddVariant(PenguinPlankDbContext context, Guid id, Guid productId, string sku, string? name) =>
        context.ProductVariants.Add(new ProductVariant
        {
            Id = id,
            ProductId = productId,
            Sku = sku,
            Name = name,
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
        });
}
