using PenguinPlank.Domain.Catalog;
namespace PenguinPlank.Application.Fulfillment;

/// <summary>The location whose stock fills orders: the workshop, and the Shopify location it is linked to.</summary>
/// <param name="LocationId">The local workshop location.</param>
/// <param name="Name">The name shown to the user: the Shopify location name when linked, otherwise the workshop name.</param>
/// <param name="IsShopifyLocation">Whether the workshop is linked to a Shopify location, so Shopify reports its stock.</param>
public sealed record FulfillmentLocation(Guid LocationId, string Name, bool IsShopifyLocation = true);

/// <summary>Why a variant's Shopify quantity cannot be used. A verified zero is not one of these.</summary>
public enum StockUnknownReason
{
    /// <summary>The quantity is known.</summary>
    None = 0,

    /// <summary>No Shopify location has been chosen as the workshop in Settings.</summary>
    WorkshopNotLinkedToShopify = 1,

    /// <summary>No Shopify sync has stored inventory for the workshop's Shopify location yet.</summary>
    NoInventorySynced = 3,

    /// <summary>The variant is not linked to a Shopify variant.</summary>
    VariantNotLinked = 4,

    /// <summary>The variant is tracked by piece, and the Shopify sync does not carry piece stock.</summary>
    SerializedTracking = 5,

    /// <summary>Shopify reported no inventory record for the variant at the workshop's Shopify location.</summary>
    NoInventoryRecord = 6,
}

/// <summary>What the reader found for one variant before the availability rule is applied.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="TrackingMode">The variant's tracking mode.</param>
/// <param name="IsLinkedToShopify">Whether a Shopify sync has linked this variant to a Shopify inventory item.</param>
/// <param name="AvailableAtWorkshop">The quantity Shopify reported at the workshop's Shopify location, one entry per record.</param>
public sealed record VariantStockFacts(Guid VariantId, TrackingMode TrackingMode, bool IsLinkedToShopify, IReadOnlyList<int> AvailableAtWorkshop);

/// <summary>What is known about the workshop's Shopify location, which decides whether any variant can be verified.</summary>
/// <param name="WorkshopLinkedToShopify">Whether a Shopify location has been chosen as the workshop.</param>
/// <param name="AnyInventorySynced">Whether Shopify quantities are stored for that location.</param>
public sealed record WorkshopLocationFacts(bool WorkshopLinkedToShopify, bool AnyInventorySynced);

/// <summary>The Shopify quantity of one variant at the workshop, or the specific reason it is unknown.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="AvailableQuantity">The verified quantity, or <see langword="null"/> when unknown.</param>
/// <param name="UnknownReason">Why the quantity is unknown, or <see cref="StockUnknownReason.None"/>.</param>
/// <param name="SyncedAtUtc">When Shopify reported the quantity, or <see langword="null"/> when there is none.</param>
/// <param name="UnitsAtOtherShopifyLocations">Units Shopify lists at other Shopify locations, which are not counted.</param>
public sealed record VariantFulfillmentStock(
    Guid VariantId,
    int? AvailableQuantity,
    StockUnknownReason UnknownReason = StockUnknownReason.None,
    DateTimeOffset? SyncedAtUtc = null,
    int UnitsAtOtherShopifyLocations = 0);

/// <summary>The workshop's Shopify quantities for a set of variants.</summary>
/// <param name="Locations">The workshop, as the one fulfillment location.</param>
/// <param name="Items">One entry per requested variant.</param>
public sealed record FulfillmentStockSnapshot(IReadOnlyList<FulfillmentLocation> Locations, IReadOnlyList<VariantFulfillmentStock> Items);

/// <summary>Reads the Shopify quantities the last sync stored for the workshop. It never writes to inventory or to Shopify.</summary>
public interface IFulfillmentStockReader
{
    /// <summary>Reads the Shopify quantity of each variant at the workshop's Shopify location.</summary>
    /// <param name="variantIds">The variants to read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The workshop and one entry per variant.</returns>
    Task<FulfillmentStockSnapshot> ReadAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken);
}

/// <summary>Decides whether a variant's Shopify quantity can be trusted and what it is.</summary>
public static class FulfillmentStockPolicy
{
    /// <summary>
    /// A quantity is verified only when the workshop is linked to a Shopify location, the variant is a quantity-tracked
    /// variant linked to Shopify, and Shopify reported a record for it at that location. A reported zero is a verified zero,
    /// and an oversold (negative) count is treated as zero.
    /// </summary>
    /// <param name="workshop">What is known about the workshop's Shopify location.</param>
    /// <param name="facts">What the reader found for the variant.</param>
    /// <returns>The verified quantity, or <see langword="null"/> with the reason it is unknown.</returns>
    public static (int? Available, StockUnknownReason Reason) Resolve(WorkshopLocationFacts workshop, VariantStockFacts facts)
    {
        ArgumentNullException.ThrowIfNull(workshop);
        ArgumentNullException.ThrowIfNull(facts);
        if (!workshop.WorkshopLinkedToShopify)
        {
            return (null, StockUnknownReason.WorkshopNotLinkedToShopify);
        }

        if (facts.TrackingMode != TrackingMode.Quantity)
        {
            return (null, StockUnknownReason.SerializedTracking);
        }

        if (!facts.IsLinkedToShopify)
        {
            return (null, StockUnknownReason.VariantNotLinked);
        }

        if (!workshop.AnyInventorySynced)
        {
            return (null, StockUnknownReason.NoInventorySynced);
        }

        if (facts.AvailableAtWorkshop.Count == 0)
        {
            return (null, StockUnknownReason.NoInventoryRecord);
        }

        long total = facts.AvailableAtWorkshop.Sum(count => (long)Math.Max(0, count));
        return ((int)Math.Min(total, int.MaxValue), StockUnknownReason.None);
    }
}
