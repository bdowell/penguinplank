using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;
namespace PenguinPlank.Infrastructure.Fulfillment;

/// <summary>
/// Reads the quantities the Shopify sync mirrored into local stock. The fulfillment locations are the locations the sync
/// created for Shopify locations plus any local location an Owner mapped to a Shopify location. There is no separate
/// fulfillment setting: the Shopify location mapping is the configuration.
/// </summary>
public sealed class EfFulfillmentStockReader : IFulfillmentStockReader
{
    private const string ShopifyPlatform = "Shopify";
    private const string LocationOwnerType = "Location";
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader.</summary>
    /// <param name="dbContext">The context to read with.</param>
    public EfFulfillmentStockReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<FulfillmentStockSnapshot> ReadAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variantIds);
        Guid[] ids = [.. variantIds.Distinct()];
        List<Guid> mappedLocationIds = await _dbContext.EntityMappings
            .AsNoTracking()
            .Where(mapping => mapping.Platform == ShopifyPlatform && mapping.OwnerType == LocationOwnerType)
            .Select(mapping => mapping.InternalId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<FulfillmentLocation> locations = await _dbContext.Locations
            .AsNoTracking()
            .Where(location => location.ActiveFlag && (location.Type == LocationType.Shopify || mappedLocationIds.Contains(location.Id)))
            .OrderBy(location => location.Name)
            .Select(location => new FulfillmentLocation(location.Id, location.Name))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (ids.Length == 0)
        {
            return new FulfillmentStockSnapshot(locations, []);
        }

        Guid[] locationIds = [.. locations.Select(location => location.LocationId)];
        Dictionary<Guid, TrackingMode> tracking = await _dbContext.ProductVariants
            .AsNoTracking()
            .Where(variant => ids.Contains(variant.Id))
            .ToDictionaryAsync(variant => variant.Id, variant => variant.TrackingMode, cancellationToken)
            .ConfigureAwait(false);
        HashSet<Guid> linked = (await _dbContext.ShopifyVariantLinks
            .AsNoTracking()
            .Where(link => ids.Contains(link.VariantId))
            .Select(link => link.VariantId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false)).ToHashSet();
        Dictionary<Guid, int> onHand = (await _dbContext.InventoryBalances
            .AsNoTracking()
            .Where(balance => ids.Contains(balance.VariantId) && locationIds.Contains(balance.LocationId))
            .Select(balance => new { balance.VariantId, balance.Quantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .GroupBy(balance => balance.VariantId)
            .ToDictionary(group => group.Key, group => group.Sum(balance => balance.Quantity));
        Dictionary<Guid, int> reserved = await ReadReservedAsync(ids, locations, cancellationToken).ConfigureAwait(false);

        bool hasLocations = locations.Count > 0;
        return new FulfillmentStockSnapshot(
            locations,
            [
                .. ids.Select(id => new VariantFulfillmentStock(
                    id,
                    FulfillmentStockPolicy.Resolve(
                        hasLocations,
                        new VariantStockFacts(
                            id,
                            tracking.GetValueOrDefault(id, TrackingMode.Serialized),
                            linked.Contains(id),
                            onHand.GetValueOrDefault(id),
                            reserved.GetValueOrDefault(id))))),
            ]);
    }

    // Event reservations are drawn from the Workshop location, so they reduce what can ship only when that location is
    // one of the fulfillment locations (an Owner mapped it to Shopify).
    private async Task<Dictionary<Guid, int>> ReadReservedAsync(Guid[] ids, List<FulfillmentLocation> locations, CancellationToken cancellationToken)
    {
        Guid[] locationIds = [.. locations.Select(location => location.LocationId)];
        bool workshopIsFulfillment = await _dbContext.Locations
            .AsNoTracking()
            .AnyAsync(location => locationIds.Contains(location.Id) && location.Type == LocationType.Workshop, cancellationToken)
            .ConfigureAwait(false);
        if (!workshopIsFulfillment)
        {
            return [];
        }

        return (await _dbContext.InventoryAllocations
            .AsNoTracking()
            .Where(allocation => ids.Contains(allocation.VariantId) && allocation.State == AllocationState.Reserved)
            .Select(allocation => new { allocation.VariantId, allocation.AllocatedQuantity, allocation.FulfilledQuantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .GroupBy(allocation => allocation.VariantId)
            .ToDictionary(group => group.Key, group => group.Sum(allocation => allocation.AllocatedQuantity - allocation.FulfilledQuantity));
    }
}
