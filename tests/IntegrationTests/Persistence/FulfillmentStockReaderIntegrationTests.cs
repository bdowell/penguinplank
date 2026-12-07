using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Fulfillment;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
using PenguinPlank.Infrastructure.ShopifySync;
namespace IntegrationTests.Persistence;

/// <summary>
/// Fulfillment stock is Shopify's reported count at the workshop's Shopify location; other Shopify locations are reported
/// but not counted; choosing the workshop's Shopify location retires the sync-created locations.
/// </summary>
public sealed class FulfillmentStockReaderIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;
    private readonly SqlServerDatabaseFixture _fixture;

    public FulfillmentStockReaderIntegrationTests(SqlServerDatabaseFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task ReadAsync_WorkshopLinked_ReturnsWorkshopCountsReasonsAndUncountedUnitsElsewhereAsync()
    {
        Guid connectionId = Guid.NewGuid();
        string account = $"{Guid.NewGuid():N}.example";
        string workshopGid = $"gid://shopify/Location/{Guid.NewGuid():N}";
        string deliveryGid = $"gid://shopify/Location/{Guid.NewGuid():N}";
        DateTimeOffset syncedAt = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);
        Guid stocked = Guid.NewGuid();
        Guid verifiedZero = Guid.NewGuid();
        Guid unlinked = Guid.NewGuid();
        Guid serialized = Guid.NewGuid();
        Guid onlyElsewhere = Guid.NewGuid();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.IntegrationConnections.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = account, ApiVersion = "2025-01" });
            context.EntityMappings.Add(Mapping(connectionId, account, workshopGid, s_workshop));
            Guid productId = Guid.NewGuid();
            context.Products.Add(new Product { Id = productId, Name = "Reader test" });
            foreach ((Guid id, TrackingMode mode) in new[]
                { (stocked, TrackingMode.Quantity), (verifiedZero, TrackingMode.Quantity), (unlinked, TrackingMode.Quantity), (serialized, TrackingMode.Serialized), (onlyElsewhere, TrackingMode.Quantity) })
            {
                context.ProductVariants.Add(new ProductVariant { Id = id, ProductId = productId, Sku = $"RD-{id:N}", TrackingMode = mode, UnitOfMeasure = "each" });
            }

            foreach (Guid linked in new[] { stocked, verifiedZero, serialized, onlyElsewhere })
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

            foreach ((Guid id, string gid, int available) in new[]
                { (stocked, workshopGid, 7), (stocked, deliveryGid, 2), (verifiedZero, workshopGid, 0), (serialized, workshopGid, 3), (onlyElsewhere, deliveryGid, 4) })
            {
                context.ShopifyInventorySnapshots.Add(new ShopifyInventorySnapshot
                {
                    Id = Guid.NewGuid(),
                    ConnectionId = connectionId,
                    ShopifyInventoryItemId = $"gid://shopify/InventoryItem/{id:N}",
                    ShopifyLocationId = gid,
                    LocationName = gid == workshopGid ? "2288 Starflower Drive" : "Local delivery",
                    Available = available,
                    SyncedAtUtc = syncedAt,
                });
            }

            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        FulfillmentStockSnapshot snapshot = await new EfFulfillmentStockReader(reading).ReadAsync(
            [stocked, verifiedZero, unlinked, serialized, onlyElsewhere], CancellationToken.None);

        VariantFulfillmentStock Item(Guid id) => snapshot.Items.Single(item => item.VariantId == id);
        Assert.Equal((7, StockUnknownReason.None, 2), (Item(stocked).AvailableQuantity, Item(stocked).UnknownReason, Item(stocked).UnitsAtOtherShopifyLocations));
        Assert.Equal(syncedAt, Item(stocked).SyncedAtUtc);
        Assert.Equal((0, StockUnknownReason.None), (Item(verifiedZero).AvailableQuantity, Item(verifiedZero).UnknownReason));
        Assert.Equal((null, StockUnknownReason.VariantNotLinked), (Item(unlinked).AvailableQuantity, Item(unlinked).UnknownReason));
        Assert.Equal((null, StockUnknownReason.SerializedTracking), (Item(serialized).AvailableQuantity, Item(serialized).UnknownReason));
        Assert.Equal((null, StockUnknownReason.NoInventoryRecord, 4), (Item(onlyElsewhere).AvailableQuantity, Item(onlyElsewhere).UnknownReason, Item(onlyElsewhere).UnitsAtOtherShopifyLocations));
        FulfillmentLocation location = Assert.Single(snapshot.Locations);
        Assert.Equal(s_workshop, location.LocationId);
        Assert.True(location.IsShopifyLocation);
    }

    [Fact]
    public async Task SetWorkshopLocation_SyncCreatedLocations_AreEmptiedRetiredAndOnlyTheChosenOneMapsToTheWorkshopAsync()
    {
        Guid connectionId = Guid.NewGuid();
        string account = $"{Guid.NewGuid():N}.example";
        string starflowerGid = $"gid://shopify/Location/{Guid.NewGuid():N}";
        string deliveryGid = $"gid://shopify/Location/{Guid.NewGuid():N}";
        Guid starflower = Guid.NewGuid();
        Guid delivery = Guid.NewGuid();
        Guid variant = Guid.NewGuid();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.IntegrationConnections.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = account, ApiVersion = "2025-01" });
            context.Locations.Add(new Location { Id = starflower, LocationCode = $"SHOPIFY-{starflower:N}", Name = "2288 Starflower Drive", Type = LocationType.Shopify });
            context.Locations.Add(new Location { Id = delivery, LocationCode = $"SHOPIFY-{delivery:N}", Name = "Local delivery", Type = LocationType.Shopify });
            context.EntityMappings.Add(Mapping(connectionId, account, starflowerGid, starflower));
            context.EntityMappings.Add(Mapping(connectionId, account, deliveryGid, delivery));
            Guid productId = Guid.NewGuid();
            context.Products.Add(new Product { Id = productId, Name = "Merge test" });
            context.ProductVariants.Add(new ProductVariant { Id = variant, ProductId = productId, Sku = $"MG-{variant:N}", TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each" });
            context.InventoryBalances.Add(new InventoryBalance { Id = Guid.NewGuid(), VariantId = variant, LocationId = starflower, Quantity = 5 });
            context.InventoryBalances.Add(new InventoryBalance { Id = Guid.NewGuid(), VariantId = variant, LocationId = delivery, Quantity = 2 });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext choosing = _fixture.CreateContext())
        {
            var store = new EfWorkshopShopifyLocationStore(choosing, new GuidIdentifierGenerator(), TimeProvider.System);

            Result<IReadOnlyList<RetiredBalance>> toRetire = await store.FindBalancesToRetireAsync(connectionId, starflowerGid, CancellationToken.None);
            Assert.Equal([(starflower, 5), (delivery, 2)], toRetire.Value.Select(item => (item.LocationId, item.Quantity)).OrderBy(item => item.Item2 == 2));
            Assert.DoesNotContain(toRetire.Value, item => item.LocationId == s_workshop);

            Result unknown = await store.MapToWorkshopAsync(connectionId, "gid://shopify/Location/never-seen", CancellationToken.None);
            Assert.Equal(ErrorCode.NotFound, unknown.Error.Code);

            Assert.True((await store.MapToWorkshopAsync(connectionId, starflowerGid, CancellationToken.None)).IsSuccess);
        }

        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        List<EntityMapping> mappings = [.. reading.EntityMappings.Where(mapping => mapping.ConnectionId == connectionId)];
        EntityMapping kept = Assert.Single(mappings);
        Assert.Equal((starflowerGid, s_workshop), (kept.ExternalId, kept.InternalId));
        Assert.False(reading.Locations.Single(location => location.Id == starflower).ActiveFlag);
        Assert.False(reading.Locations.Single(location => location.Id == delivery).ActiveFlag);
        Assert.True(reading.Locations.Single(location => location.Id == s_workshop).ActiveFlag);

        var sync = new EfShopifySyncStore(reading, new GuidIdentifierGenerator(), TimeProvider.System);
        Assert.Equal(starflowerGid, await sync.GetWorkshopShopifyLocationIdAsync(connectionId, CancellationToken.None));
        Guid ensured = await sync.EnsureLocationAsync(
            new PenguinPlank.Application.ShopifySync.ShopifySyncConnection(connectionId, "Shopify", account, "2025-01"),
            new PenguinPlank.Application.ShopifySync.ShopifyLocation(starflowerGid, "2288 Starflower Drive"),
            CancellationToken.None);
        Assert.Equal(s_workshop, ensured);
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

    [Fact]
    public async Task LinkWorkshopShopifyLocationAsync_NoMapping_AddsOneToTheWorkshopAsync()
    {
        Guid connectionId = Guid.NewGuid();
        string account = $"{Guid.NewGuid():N}.example";
        string shopGid = $"gid://shopify/Location/{Guid.NewGuid():N}";
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.IntegrationConnections.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = account, ApiVersion = "2025-01" });
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext writing = _fixture.CreateContext())
        {
            var store = new EfShopifySyncStore(writing, new GuidIdentifierGenerator(), TimeProvider.System);
            string? linked = await store.LinkWorkshopShopifyLocationAsync(
                new PenguinPlank.Application.ShopifySync.ShopifySyncConnection(connectionId, "Shopify", account, "2025-01"),
                new PenguinPlank.Application.ShopifySync.ShopifyLocation(shopGid, "2288 Starflower Drive"),
                CancellationToken.None);
            Assert.Equal(shopGid, linked);
        }

        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        EntityMapping mapping = Assert.Single(reading.EntityMappings.Where(item => item.ConnectionId == connectionId));
        Assert.Equal((shopGid, s_workshop, "Location"), (mapping.ExternalId, mapping.InternalId, mapping.OwnerType));
        var sync = new EfShopifySyncStore(reading, new GuidIdentifierGenerator(), TimeProvider.System);
        Assert.Equal(shopGid, await sync.GetWorkshopShopifyLocationIdAsync(connectionId, CancellationToken.None));
    }

    [Fact]
    public async Task LinkWorkshopShopifyLocationAsync_MappedToASyncCreatedLocation_PointsItAtTheWorkshopAsync()
    {
        Guid connectionId = Guid.NewGuid();
        string account = $"{Guid.NewGuid():N}.example";
        string shopGid = $"gid://shopify/Location/{Guid.NewGuid():N}";
        Guid created = Guid.NewGuid();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.IntegrationConnections.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = account, ApiVersion = "2025-01" });
            context.Locations.Add(new Location { Id = created, LocationCode = $"SHOPIFY-{created:N}", Name = "2288 Starflower Drive", Type = LocationType.Shopify });
            context.EntityMappings.Add(Mapping(connectionId, account, shopGid, created));
            await context.SaveChangesAsync();
        }

        await using (PenguinPlankDbContext writing = _fixture.CreateContext())
        {
            var store = new EfShopifySyncStore(writing, new GuidIdentifierGenerator(), TimeProvider.System);
            await store.LinkWorkshopShopifyLocationAsync(
                new PenguinPlank.Application.ShopifySync.ShopifySyncConnection(connectionId, "Shopify", account, "2025-01"),
                new PenguinPlank.Application.ShopifySync.ShopifyLocation(shopGid, "2288 Starflower Drive"),
                CancellationToken.None);
        }

        await using PenguinPlankDbContext reading = _fixture.CreateContext();
        EntityMapping mapping = Assert.Single(reading.EntityMappings.Where(item => item.ConnectionId == connectionId));
        Assert.Equal(s_workshop, mapping.InternalId);
    }

    [Fact]
    public async Task ReadAsync_NoVariants_ReturnsNoItemsAsync()
    {
        await using PenguinPlankDbContext reading = _fixture.CreateContext();

        FulfillmentStockSnapshot snapshot = await new EfFulfillmentStockReader(reading).ReadAsync([], CancellationToken.None);

        Assert.Empty(snapshot.Items);
    }

    private static EntityMapping Mapping(Guid connectionId, string account, string shopifyLocationId, Guid localLocationId) => new()
    {
        Id = Guid.NewGuid(),
        ConnectionId = connectionId,
        Platform = "Shopify",
        Account = account,
        ExternalId = shopifyLocationId,
        OwnerType = "Location",
        InternalId = localLocationId,
    };
}
