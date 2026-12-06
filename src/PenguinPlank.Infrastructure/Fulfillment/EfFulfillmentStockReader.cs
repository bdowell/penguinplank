using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Markets;
using PenguinPlank.Infrastructure.Persistence;
namespace PenguinPlank.Infrastructure.Fulfillment;

/// <summary>
/// Reads the available quantity Shopify reported at the last sync for the workshop's Shopify location. The business holds
/// stock in one place, so that count is the stock that can fill orders. Units Shopify lists at any other Shopify location
/// are reported separately and never counted.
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
        Guid? workshopId = await WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);
        var workshopLinks = workshopId is Guid workshop
            ? await _dbContext.EntityMappings
                .AsNoTracking()
                .Where(mapping => mapping.OwnerType == LocationOwnerType && mapping.InternalId == workshop)
                .Select(mapping => new { mapping.ConnectionId, mapping.ExternalId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false)
            : [];
        string workshopName = workshopId is Guid known
            ? await _dbContext.Locations.AsNoTracking().Where(location => location.Id == known).Select(location => location.Name)
                .SingleAsync(cancellationToken).ConfigureAwait(false)
            : "Workshop";

        Guid[] connectionIds = [.. workshopLinks.Select(link => link.ConnectionId).Distinct()];
        List<ShopifyInventorySnapshot> snapshots = connectionIds.Length == 0
            ? []
            : await _dbContext.ShopifyInventorySnapshots
                .AsNoTracking()
                .Where(row => connectionIds.Contains(row.ConnectionId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        bool IsWorkshopRow(ShopifyInventorySnapshot row) =>
            workshopLinks.Any(link => link.ConnectionId == row.ConnectionId && link.ExternalId == row.ShopifyLocationId);
        string? shopifyName = snapshots.Where(IsWorkshopRow).OrderByDescending(row => row.SyncedAtUtc).Select(row => row.LocationName).FirstOrDefault();
        List<FulfillmentLocation> locations = workshopId is Guid id
            ? [new FulfillmentLocation(id, shopifyName ?? workshopName, workshopLinks.Count > 0)]
            : [];
        if (ids.Length == 0)
        {
            return new FulfillmentStockSnapshot(locations, []);
        }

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

        var workshopFacts = new WorkshopLocationFacts(workshopLinks.Count > 0, snapshots.Any(IsWorkshopRow));
        var items = new List<VariantFulfillmentStock>();
        foreach (Guid variantId in ids)
        {
            List<ShopifyInventorySnapshot> rows =
            [
                .. links.Where(link => link.VariantId == variantId)
                    .SelectMany(link => snapshots.Where(row => row.ConnectionId == link.ConnectionId && row.ShopifyInventoryItemId == link.ShopifyInventoryItemId)),
            ];
            List<ShopifyInventorySnapshot> atWorkshop = [.. rows.Where(IsWorkshopRow)];
            int elsewhere = (int)Math.Min(int.MaxValue, rows.Where(row => !IsWorkshopRow(row)).Sum(row => (long)Math.Max(0, row.Available)));
            (int? available, StockUnknownReason reason) = FulfillmentStockPolicy.Resolve(
                workshopFacts,
                new VariantStockFacts(
                    variantId,
                    tracking.GetValueOrDefault(variantId, TrackingMode.Serialized),
                    links.Any(link => link.VariantId == variantId),
                    [.. atWorkshop.Select(row => row.Available)]));
            items.Add(new VariantFulfillmentStock(
                variantId,
                available,
                reason,
                atWorkshop.Count == 0 ? null : atWorkshop.Min(row => row.SyncedAtUtc),
                elsewhere));
        }

        return new FulfillmentStockSnapshot(locations, items);
    }
}
