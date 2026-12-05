using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Fulfillment;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Concurrency;
namespace IntegrationTests.Persistence;

/// <summary>Fulfillment stock uses explicit active locations and distinguishes verified zero from unknown.</summary>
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
            context.InventoryAllocations.Add(new InventoryAllocation { Id = Guid.NewGuid(), EventId = Guid.NewGuid(), VariantId = onlyInWorkshop, AllocatedQuantity = 2 });
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        FulfillmentStockSnapshot unconfigured = await new EfFulfillmentStockReader(reading).ReadAsync([stocked], CancellationToken.None);
        Assert.Empty(unconfigured.Locations);
        Assert.Null(Assert.Single(unconfigured.Items).AvailableQuantity);

        var settings = new EfFulfillmentLocationSettings(reading, new EfConcurrentUpdateExecutor(reading), TimeProvider.System);
        IReadOnlyList<FulfillmentLocationSetting> choices = await settings.ListAsync(CancellationToken.None);
        FulfillmentLocationSetting shopify = Assert.Single(choices, location => location.Id == shopifyLocation);
        FulfillmentLocationSetting workshop = Assert.Single(choices, location => location.Id == workshopLocation);
        Assert.False(shopify.Enabled);
        Assert.False(workshop.Enabled);
        Assert.True(ETag.TryParse(shopify.ETag, out byte[] shopifyVersion));
        Assert.True((await settings.SetAsync(shopifyLocation, true, shopifyVersion, CancellationToken.None)).IsSuccess);
        Result stale = await settings.SetAsync(shopifyLocation, false, shopifyVersion, CancellationToken.None);
        Assert.Equal(ErrorCode.StaleVersion, stale.Error.Code);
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

        Assert.True(ETag.TryParse(workshop.ETag, out byte[] workshopVersion));
        Assert.True((await settings.SetAsync(workshopLocation, true, workshopVersion, CancellationToken.None)).IsSuccess);
        FulfillmentStockSnapshot both = await new EfFulfillmentStockReader(reading).ReadAsync([onlyInWorkshop], CancellationToken.None);
        Assert.Equal(2, Assert.Single(both.Items).AvailableQuantity);
        Assert.Contains(both.Locations, location => location.LocationId == workshopLocation);
    }

    [Fact]
    public async Task ReadAsync_NoVariants_ReturnsNoItemsAsync()
    {
        await using PenguinPlankDbContext reading = _fixture.CreateContext();

        FulfillmentStockSnapshot snapshot = await new EfFulfillmentStockReader(reading).ReadAsync([], CancellationToken.None);

        Assert.Empty(snapshot.Items);
    }
}
