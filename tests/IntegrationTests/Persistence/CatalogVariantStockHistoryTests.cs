using PenguinPlank.Application.Catalog.Persistence;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Catalog.Persistence;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests proving <see cref="EfCatalogVariantStore.GetVariantFactsAsync"/> reports real
/// stock history from the inventory ledger against a real SQL Server database built from the
/// actual migrations (requirement 1.14; coding-standards §7).
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class CatalogVariantStockHistoryTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public CatalogVariantStockHistoryTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task GetVariantFactsAsync_BeforeAndAfterFirstMovement_ReportsStockHistoryOnlyAfterAsync()
    {
        Guid variantId = await InsertVariantAsync();
        Guid otherVariantId = await InsertVariantAsync();

        VariantFacts before = await GetFactsAsync(variantId);

        await InsertMovementLineAsync(variantId);

        VariantFacts after = await GetFactsAsync(variantId);
        VariantFacts other = await GetFactsAsync(otherVariantId);

        Assert.False(before.HasStockHistory);
        Assert.True(after.HasStockHistory);
        Assert.False(other.HasStockHistory);
    }

    private async Task<VariantFacts> GetFactsAsync(Guid variantId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var store = new EfCatalogVariantStore(context);

        VariantFacts? facts = await store.GetVariantFactsAsync(variantId, CancellationToken.None);

        return Assert.IsType<VariantFacts>(facts);
    }

    private async Task<Guid> InsertVariantAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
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
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        await context.SaveChangesAsync();

        return variant.Id;
    }

    private async Task InsertMovementLineAsync(Guid variantId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var movement = new InventoryMovement
        {
            Id = Guid.NewGuid(),
            MovementType = "Receipt",
            MovementDate = DateTimeOffset.UnixEpoch,
        };
        context.InventoryMovements.Add(movement);
        context.InventoryMovementLines.Add(new InventoryMovementLine
        {
            Id = Guid.NewGuid(),
            InventoryMovementId = movement.Id,
            VariantId = variantId,
            Quantity = 1,
        });
        await context.SaveChangesAsync();
    }
}
