using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;
namespace PenguinPlank.Infrastructure.Fulfillment;

/// <summary>
/// Reads, for the locations the Owner selected for fulfillment, the available quantity Shopify reported at the last sync.
/// Each selected location is matched to its Shopify location through the sync's location mapping. Local stock balances are
/// not used: they move with local sales between syncs and cannot tell a reported zero from a missing record.
/// </summary>
public sealed class EfFulfillmentStockReader : IFulfillmentStockReader
{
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
        var selected = await _dbContext.Locations
            .AsNoTracking()
            .Where(location => location.ActiveFlag && location.FulfillmentEnabled)
            .OrderBy(location => location.Name)
            .Select(location => new { location.Id, location.Name })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        Guid[] selectedIds = [.. selected.Select(location => location.Id)];

        // The sync records which Shopify location (ExternalId) each local location (InternalId) mirrors, per connection.
        var shopifyLocations = await _dbContext.EntityMappings
            .AsNoTracking()
            .Where(mapping => mapping.OwnerType == LocationOwnerType && selectedIds.Contains(mapping.InternalId))
            .Select(mapping => new { mapping.ConnectionId, mapping.ExternalId, mapping.InternalId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<FulfillmentLocation> locations =
        [
            .. selected.Select(location => new FulfillmentLocation(
                location.Id, location.Name, shopifyLocations.Any(mapping => mapping.InternalId == location.Id))),
        ];
        if (ids.Length == 0)
        {
            return new FulfillmentStockSnapshot(locations, []);
        }

        string[] shopifyLocationIds = [.. shopifyLocations.Select(mapping => mapping.ExternalId).Distinct()];
        List<ShopifyInventorySnapshot> snapshots = (await _dbContext.ShopifyInventorySnapshots
            .AsNoTracking()
            .Where(row => shopifyLocationIds.Contains(row.ShopifyLocationId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .Where(row => shopifyLocations.Any(mapping => mapping.ConnectionId == row.ConnectionId && mapping.ExternalId == row.ShopifyLocationId))
            .ToList();
        Dictionary<Guid, TrackingMode> tracking = await _dbContext.ProductVariants
            .AsNoTracking()
            .Where(variant => ids.Contains(variant.Id))
            .ToDictionaryAsync(variant => variant.Id, variant => variant.TrackingMode, cancellationToken)
            .ConfigureAwait(false);
        var links = await _dbContext.ShopifyVariantLinks
            .AsNoTracking()
            .Where(link => ids.Contains(link.VariantId))
            .Select(link => new { link.VariantId, link.ConnectionId, link.ShopifyInventoryItemId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var locationFacts = new SelectedLocationFacts(selected.Count > 0, shopifyLocations.Count > 0, snapshots.Count > 0);
        var items = new List<VariantFulfillmentStock>();
        foreach (Guid id in ids)
        {
            List<ShopifyInventorySnapshot> rows =
            [
                .. links.Where(link => link.VariantId == id)
                    .SelectMany(link => snapshots.Where(row => row.ConnectionId == link.ConnectionId && row.ShopifyInventoryItemId == link.ShopifyInventoryItemId)),
            ];
            (int? available, StockUnknownReason reason) = FulfillmentStockPolicy.Resolve(
                locationFacts,
                new VariantStockFacts(
                    id,
                    tracking.GetValueOrDefault(id, TrackingMode.Serialized),
                    links.Any(link => link.VariantId == id),
                    [.. rows.Select(row => row.Available)]));
            items.Add(new VariantFulfillmentStock(id, available, reason, rows.Count == 0 ? null : rows.Min(row => row.SyncedAtUtc)));
        }

        return new FulfillmentStockSnapshot(locations, items);
    }
}
