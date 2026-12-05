using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Fulfillment;
using PenguinPlank.Infrastructure.Persistence;
namespace IntegrationTests.Persistence;

/// <summary>Fulfillment stock comes only from synced Shopify locations and distinguishes verified zero from unknown.</summary>
public sealed class FulfillmentStockReaderIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public FulfillmentStockReaderIntegrationTests(SqlServerDatabaseFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task ReadAsync_SyncedVariants_ReturnsVerifiedQuantitiesAndNullForUnlinkedOrSerializedAsync()
    {
        Guid connectionId = Guid.NewGuid();
        Guid shopifyLocation = Guid.NewGuid();
        Guid workshopLocation = Guid.NewGuid();
        Guid stocked = Guid.NewGuid();
        Guid verifiedZero = Guid.NewGuid();
        Guid unlinked = Guid.NewGuid();
        Guid serialized = Guid.NewGuid();
        Guid onlyInWorkshop = Guid.NewGuid();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.IntegrationConnections.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = $"{Guid.NewGuid():N}.example", ApiVersion = "2025-01" });
            context.Locations.Add(new Location { Id = shopifyLocation, LocationCode = $"SHOPIFY-{Guid.NewGuid():N}", Name = "Test Shopify location", Type = LocationType.Shopify });
            context.Locations.Add(new Location { Id = workshopLocation, LocationCode = $"WS-{Guid.NewGuid():N}", Name = "Other workshop", Type = LocationType.Workshop });
            Guid productId = Guid.NewGuid();
            context.Products.Add(new Product { Id = productId, Name = "Reader test" });
            foreach ((Guid id, TrackingMode mode) in new[]
                { (stocked, TrackingMode.Quantity), (verifiedZero, TrackingMode.Quantity), (unlinked, TrackingMode.Quantity), (serialized, TrackingMode.Serialized), (onlyInWorkshop, TrackingMode.Quantity) })
            {
                context.ProductVariants.Add(new ProductVariant { Id = id, ProductId = productId, Sku = $"RD-{id:N}", TrackingMode = mode, UnitOfMeasure = "each" });
            }

            foreach (Guid linked in new[] { stocked, verifiedZero, serialized, onlyInWorkshop })
            {
                context.ShopifyVariantLinks.Add(new ShopifyVariantLink
                {
                    Id = Guid.NewGuid(),
                    ConnectionId = connectionId,
                    VariantId = linked,
                    ShopifyVariantId = $"gid://shopify/ProductVariant/{linked:N}",
                    ShopifyInventoryItemId = $"gid://shopify/InventoryItem/{linked:N}",
                });
            }

            context.InventoryBalances.Add(new InventoryBalance { Id = Guid.NewGuid(), VariantId = stocked, LocationId = shopifyLocation, Quantity = 7 });
            context.InventoryBalances.Add(new InventoryBalance { Id = Guid.NewGuid(), VariantId = unlinked, LocationId = shopifyLocation, Quantity = 9 });
            context.InventoryBalances.Add(new InventoryBalance { Id = Guid.NewGuid(), VariantId = serialized, LocationId = shopifyLocation, Quantity = 3 });
            context.InventoryBalances.Add(new InventoryBalance { Id = Guid.NewGuid(), VariantId = onlyInWorkshop, LocationId = workshopLocation, Quantity = 4 });
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        FulfillmentStockSnapshot snapshot = await new EfFulfillmentStockReader(reading).ReadAsync(
            [stocked, verifiedZero, unlinked, serialized, onlyInWorkshop], CancellationToken.None);

        int? Available(Guid id) => snapshot.Items.Single(item => item.VariantId == id).AvailableQuantity;
        Assert.Equal(7, Available(stocked));
        Assert.Equal(0, Available(verifiedZero));
        Assert.Null(Available(unlinked));
        Assert.Null(Available(serialized));
        Assert.Equal(0, Available(onlyInWorkshop));
        Assert.Contains(snapshot.Locations, location => location.LocationId == shopifyLocation);
        Assert.DoesNotContain(snapshot.Locations, location => location.LocationId == workshopLocation);
    }

    [Fact]
    public async Task ReadAsync_NoVariants_ReturnsNoItemsAsync()
    {
        await using PenguinPlankDbContext reading = _fixture.CreateContext();

        FulfillmentStockSnapshot snapshot = await new EfFulfillmentStockReader(reading).ReadAsync([], CancellationToken.None);

        Assert.Empty(snapshot.Items);
    }
}
