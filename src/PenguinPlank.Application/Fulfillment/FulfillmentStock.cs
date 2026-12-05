using PenguinPlank.Domain.Catalog;
namespace PenguinPlank.Application.Fulfillment;

/// <summary>A location explicitly selected to count toward fulfillment.</summary>
/// <param name="LocationId">The local location.</param>
/// <param name="Name">The location name.</param>
/// <param name="IsShopifyLocation">Whether the Shopify sync maps this location to a Shopify location, so it has Shopify quantities.</param>
public sealed record FulfillmentLocation(Guid LocationId, string Name, bool IsShopifyLocation = true);

/// <summary>Why a variant's Shopify quantity cannot be used. A verified zero is not one of these.</summary>
public enum StockUnknownReason
{
    /// <summary>The quantity is known.</summary>
    None = 0,

    /// <summary>No location is selected for fulfillment in Settings.</summary>
    NoLocationsSelected = 1,

    /// <summary>The selected locations are not Shopify locations, so Shopify reports nothing for them.</summary>
    SelectedLocationsNotInShopify = 2,

    /// <summary>No Shopify sync has stored inventory for the selected locations yet.</summary>
    NoInventorySynced = 3,

    /// <summary>The variant is not linked to a Shopify variant.</summary>
    VariantNotLinked = 4,

    /// <summary>The variant is tracked by piece, and the Shopify sync does not carry piece stock.</summary>
    SerializedTracking = 5,

    /// <summary>Shopify reported no inventory record for the variant at the selected locations.</summary>
    NoInventoryRecord = 6,
}

/// <summary>What the reader found for one variant before the availability rule is applied.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="TrackingMode">The variant's tracking mode.</param>
/// <param name="IsLinkedToShopify">Whether a Shopify sync has linked this variant to a Shopify inventory item.</param>
/// <param name="AvailableAtSelectedLocations">The quantity Shopify reported at each selected location that has a record for the variant.</param>
public sealed record VariantStockFacts(Guid VariantId, TrackingMode TrackingMode, bool IsLinkedToShopify, IReadOnlyList<int> AvailableAtSelectedLocations);

/// <summary>What is known about the selected locations, which decides whether any variant can be verified at all.</summary>
/// <param name="AnyLocationSelected">Whether at least one location is selected for fulfillment.</param>
/// <param name="AnySelectedLocationInShopify">Whether at least one selected location maps to a Shopify location.</param>
/// <param name="AnyInventorySynced">Whether Shopify quantities are stored for any selected location.</param>
public sealed record SelectedLocationFacts(bool AnyLocationSelected, bool AnySelectedLocationInShopify, bool AnyInventorySynced);

/// <summary>The Shopify quantity of one variant, or the specific reason it is unknown.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="AvailableQuantity">The verified quantity, or <see langword="null"/> when unknown.</param>
/// <param name="UnknownReason">Why the quantity is unknown, or <see cref="StockUnknownReason.None"/>.</param>
/// <param name="SyncedAtUtc">When Shopify reported the quantity, or <see langword="null"/> when there is none.</param>
public sealed record VariantFulfillmentStock(Guid VariantId, int? AvailableQuantity, StockUnknownReason UnknownReason = StockUnknownReason.None, DateTimeOffset? SyncedAtUtc = null);

/// <summary>The Shopify quantities for a set of variants and the selected locations they came from.</summary>
/// <param name="Locations">The locations selected for fulfillment.</param>
/// <param name="Items">One entry per requested variant.</param>
public sealed record FulfillmentStockSnapshot(IReadOnlyList<FulfillmentLocation> Locations, IReadOnlyList<VariantFulfillmentStock> Items);

/// <summary>Reads the Shopify quantities the last sync stored for the selected locations. It never writes to inventory or to Shopify.</summary>
public interface IFulfillmentStockReader
{
    /// <summary>Reads the Shopify quantity of each variant at the locations selected for fulfillment.</summary>
    /// <param name="variantIds">The variants to read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The selected locations and one entry per variant.</returns>
    Task<FulfillmentStockSnapshot> ReadAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken);
}

/// <summary>Decides whether a variant's Shopify quantity can be trusted and what it is.</summary>
public static class FulfillmentStockPolicy
{
    /// <summary>
    /// A quantity is verified only when a selected location is a synced Shopify location, the variant is a quantity-tracked
    /// variant linked to Shopify, and Shopify reported a record for it at a selected location. A reported zero is a verified
    /// zero. Each location counts at least zero, so an oversold location cannot hide stock at another.
    /// </summary>
    /// <param name="locations">What is known about the selected locations.</param>
    /// <param name="facts">What the reader found for the variant.</param>
    /// <returns>The verified quantity, or <see langword="null"/> with the reason it is unknown.</returns>
    public static (int? Available, StockUnknownReason Reason) Resolve(SelectedLocationFacts locations, VariantStockFacts facts)
    {
        ArgumentNullException.ThrowIfNull(locations);
        ArgumentNullException.ThrowIfNull(facts);
        if (!locations.AnyLocationSelected)
        {
            return (null, StockUnknownReason.NoLocationsSelected);
        }

        if (!locations.AnySelectedLocationInShopify)
        {
            return (null, StockUnknownReason.SelectedLocationsNotInShopify);
        }

        if (facts.TrackingMode != TrackingMode.Quantity)
        {
            return (null, StockUnknownReason.SerializedTracking);
        }

        if (!facts.IsLinkedToShopify)
        {
            return (null, StockUnknownReason.VariantNotLinked);
        }

        if (!locations.AnyInventorySynced)
        {
            return (null, StockUnknownReason.NoInventorySynced);
        }

        if (facts.AvailableAtSelectedLocations.Count == 0)
        {
            return (null, StockUnknownReason.NoInventoryRecord);
        }

        long total = facts.AvailableAtSelectedLocations.Sum(count => (long)Math.Max(0, count));
        return ((int)Math.Min(total, int.MaxValue), StockUnknownReason.None);
    }
}
