using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Fulfillment;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Concurrency;
using PenguinPlank.Infrastructure.ShopifySync;
namespace IntegrationTests.Persistence;

/// <summary>Fulfillment stock is Shopify's reported count at the locations selected in Settings; a verified zero differs from unknown.</summary>
public sealed class FulfillmentStockReaderIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;

    public FulfillmentStockReaderIntegrationTests(SqlServerDatabaseFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task ReadAsync_SelectedShopifyLocation_ReturnsShopifyCountsWithReasonsForUnknownsAsync()
    {
        Guid connectionId = Guid.NewGuid();
        string account = $"{Guid.NewGuid():N}.example";
        string shopifyLocationGid = $"gid://shopify/Location/{Guid.NewGuid():N}";
        DateTimeOffset syncedAt = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);
        Guid shopifyLocation = Guid.NewGuid();
        Guid workshopLocation = Guid.NewGuid();
        Guid stocked = Guid.NewGuid();
        Guid verifiedZero = Guid.NewGuid();
        Guid unlinked = Guid.NewGuid();
        Guid serialized = Guid.NewGuid();
        Guid noRecord = Guid.NewGuid();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.IntegrationConnections.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = account, ApiVersion = "2025-01" });
            context.Locations.Add(new Location { Id = shopifyLocation, LocationCode = $"SHOPIFY-{Guid.NewGuid():N}", Name = "Test Shopify location", Type = LocationType.Shopify });
            context.Locations.Add(new Location { Id = workshopLocation, LocationCode = $"WS-{Guid.NewGuid():N}", Name = "Other workshop", Type = LocationType.Workshop });

            // The sync's record that the local Shopify location mirrors this Shopify location.
            context.EntityMappings.Add(new EntityMapping
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                Platform = "Shopify",
                Account = account,
                ExternalId = shopifyLocationGid,
                OwnerType = "Location",
                InternalId = shopifyLocation,
            });
            Guid productId = Guid.NewGuid();
            context.Products.Add(new Product { Id = productId, Name = "Reader test" });
            foreach ((Guid id, TrackingMode mode) in new[]
                { (stocked, TrackingMode.Quantity), (verifiedZero, TrackingMode.Quantity), (unlinked, TrackingMode.Quantity), (serialized, TrackingMode.Serialized), (noRecord, TrackingMode.Quantity) })
            {
                context.ProductVariants.Add(new ProductVariant { Id = id, ProductId = productId, Sku = $"RD-{id:N}", TrackingMode = mode, UnitOfMeasure = "each" });
            }

            foreach (Guid linked in new[] { stocked, verifiedZero, serialized, noRecord })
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

            foreach ((Guid id, int available) in new[] { (stocked, 7), (verifiedZero, 0), (serialized, 3) })
            {
                context.ShopifyInventorySnapshots.Add(new ShopifyInventorySnapshot
                {
                    Id = Guid.NewGuid(),
                    ConnectionId = connectionId,
                    ShopifyInventoryItemId = $"gid://shopify/InventoryItem/{id:N}",
                    ShopifyLocationId = shopifyLocationGid,
                    LocationName = "Test Shopify location",
                    Available = available,
                    SyncedAtUtc = syncedAt,
                });
            }

            // Local balances that disagree with Shopify must be ignored.
            context.InventoryBalances.Add(new InventoryBalance { Id = Guid.NewGuid(), VariantId = stocked, LocationId = shopifyLocation, Quantity = 100 });
            context.InventoryBalances.Add(new InventoryBalance { Id = Guid.NewGuid(), VariantId = noRecord, LocationId = shopifyLocation, Quantity = 9 });
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        FulfillmentStockSnapshot unconfigured = await new EfFulfillmentStockReader(reading).ReadAsync([stocked], CancellationToken.None);
        Assert.Empty(unconfigured.Locations);
        Assert.Equal((null, StockUnknownReason.NoLocationsSelected), Pair(Assert.Single(unconfigured.Items)));

        var settings = new EfFulfillmentLocationSettings(reading, new EfConcurrentUpdateExecutor(reading), TimeProvider.System);
        IReadOnlyList<FulfillmentLocationSetting> choices = await settings.ListAsync(CancellationToken.None);
        FulfillmentLocationSetting shopify = Assert.Single(choices, location => location.Id == shopifyLocation);
        FulfillmentLocationSetting workshop = Assert.Single(choices, location => location.Id == workshopLocation);
        Assert.False(shopify.Enabled);
        Assert.False(workshop.Enabled);

        // Only the workshop selected: it is not a Shopify location, so Shopify reports nothing for it.
        Assert.True(ETag.TryParse(workshop.ETag, out byte[] workshopVersion));
        Assert.True((await settings.SetAsync(workshopLocation, true, workshopVersion, CancellationToken.None)).IsSuccess);
        FulfillmentStockSnapshot workshopOnly = await new EfFulfillmentStockReader(reading).ReadAsync([stocked], CancellationToken.None);
        Assert.Equal((null, StockUnknownReason.SelectedLocationsNotInShopify), Pair(Assert.Single(workshopOnly.Items)));
        Assert.False(Assert.Single(workshopOnly.Locations).IsShopifyLocation);

        Assert.True(ETag.TryParse(shopify.ETag, out byte[] shopifyVersion));
        Assert.True((await settings.SetAsync(shopifyLocation, true, shopifyVersion, CancellationToken.None)).IsSuccess);
        Result stale = await settings.SetAsync(shopifyLocation, false, shopifyVersion, CancellationToken.None);
        Assert.Equal(ErrorCode.StaleVersion, stale.Error.Code);
        FulfillmentStockSnapshot snapshot = await new EfFulfillmentStockReader(reading).ReadAsync(
            [stocked, verifiedZero, unlinked, serialized, noRecord], CancellationToken.None);

        VariantFulfillmentStock Item(Guid id) => snapshot.Items.Single(item => item.VariantId == id);
        Assert.Equal((7, StockUnknownReason.None), Pair(Item(stocked)));
        Assert.Equal(syncedAt, Item(stocked).SyncedAtUtc);
        Assert.Equal((0, StockUnknownReason.None), Pair(Item(verifiedZero)));
        Assert.Equal((null, StockUnknownReason.VariantNotLinked), Pair(Item(unlinked)));
        Assert.Equal((null, StockUnknownReason.SerializedTracking), Pair(Item(serialized)));
        Assert.Equal((null, StockUnknownReason.NoInventoryRecord), Pair(Item(noRecord)));
        Assert.Contains(snapshot.Locations, location => location.LocationId == shopifyLocation && location.IsShopifyLocation);
        Assert.Contains(snapshot.Locations, location => location.LocationId == workshopLocation && !location.IsShopifyLocation);
    }

    [Fact]
    public async Task ReplaceInventorySnapshotAsync_SecondSync_UpdatesAddsAndRemovesRowsForThatConnectionOnlyAsync()
    {
        Guid connectionId = Guid.NewGuid();
        Guid otherConnectionId = Guid.NewGuid();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.IntegrationConnections.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = $"{Guid.NewGuid():N}.example", ApiVersion = "2025-01" });
            context.IntegrationConnections.Add(new IntegrationConnection { Id = otherConnectionId, Platform = "Shopify", Account = $"{Guid.NewGuid():N}.example", ApiVersion = "2025-01" });
            await context.SaveChangesAsync();
        }

        DateTimeOffset first = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);
        DateTimeOffset second = first.AddHours(2);
        await using (PenguinPlankDbContext writing = _fixture.CreateContext())
        {
            var store = new EfShopifySyncStore(writing, new GuidIdentifierGenerator(), TimeProvider.System);
            await store.ReplaceInventorySnapshotAsync(otherConnectionId, [new("item-x", "loc-1", "Other", 4)], first, CancellationToken.None);
            await store.ReplaceInventorySnapshotAsync(connectionId, [new("item-a", "loc-1", "Warehouse", 5), new("item-b", "loc-1", "Warehouse", 2)], first, CancellationToken.None);
            await store.ReplaceInventorySnapshotAsync(connectionId, [new("item-a", "loc-1", "Warehouse", 0), new("item-c", "loc-1", "Warehouse", 8)], second, CancellationToken.None);
        }

        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        Dictionary<string, ShopifyInventorySnapshot> rows = reading.ShopifyInventorySnapshots
            .Where(row => row.ConnectionId == connectionId)
            .ToDictionary(row => row.ShopifyInventoryItemId);
        Assert.Equal(["item-a", "item-c"], rows.Keys.Order());
        Assert.Equal((0, second), (rows["item-a"].Available, rows["item-a"].SyncedAtUtc));
        Assert.Equal(8, rows["item-c"].Available);
        Assert.Single(reading.ShopifyInventorySnapshots.Where(row => row.ConnectionId == otherConnectionId));
    }

    private static (int? Available, StockUnknownReason Reason) Pair(VariantFulfillmentStock item) => (item.AvailableQuantity, item.UnknownReason);

    [Fact]
    public async Task ReadAsync_NoVariants_ReturnsNoItemsAsync()
    {
        await using PenguinPlankDbContext reading = _fixture.CreateContext();

        FulfillmentStockSnapshot snapshot = await new EfFulfillmentStockReader(reading).ReadAsync([], CancellationToken.None);

        Assert.Empty(snapshot.Items);
    }
}
