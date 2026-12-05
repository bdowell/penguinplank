using PenguinPlank.Domain.Catalog;
namespace PenguinPlank.Application.Fulfillment;

/// <summary>A location whose stock counts toward fulfillment because the Shopify sync mirrors Shopify into it.</summary>
/// <param name="LocationId">The local location.</param>
/// <param name="Name">The location name.</param>
public sealed record FulfillmentLocation(Guid LocationId, string Name);

/// <summary>What the reader found for one variant before the availability rule is applied.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="TrackingMode">The variant's tracking mode.</param>
/// <param name="IsLinkedToShopify">Whether a Shopify sync has linked this variant to a Shopify inventory item.</param>
/// <param name="OnHand">The summed balance across the fulfillment locations.</param>
/// <param name="Reserved">Active event reservations held against a fulfillment location.</param>
public sealed record VariantStockFacts(Guid VariantId, TrackingMode TrackingMode, bool IsLinkedToShopify, int OnHand, int Reserved);

/// <summary>The sellable finished-goods quantity of one variant, or <see langword="null"/> when it cannot be verified.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="AvailableQuantity">The verified quantity, or <see langword="null"/> when unknown.</param>
public sealed record VariantFulfillmentStock(Guid VariantId, int? AvailableQuantity);

/// <summary>The fulfillment stock for a set of variants and the locations it was read from.</summary>
/// <param name="Locations">The fulfillment locations that were read.</param>
/// <param name="Items">One entry per requested variant.</param>
public sealed record FulfillmentStockSnapshot(IReadOnlyList<FulfillmentLocation> Locations, IReadOnlyList<VariantFulfillmentStock> Items);

/// <summary>Reads synced finished-goods quantities. It never writes to inventory or to Shopify.</summary>
public interface IFulfillmentStockReader
{
    /// <summary>Reads the fulfillment stock of the variants.</summary>
    /// <param name="variantIds">The variants to read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The locations used and one stock entry per variant.</returns>
    Task<FulfillmentStockSnapshot> ReadAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken);
}

/// <summary>Decides whether a variant's synced quantity can be trusted and what is available.</summary>
public static class FulfillmentStockPolicy
{
    /// <summary>
    /// A quantity is verified only when at least one fulfillment location exists, the variant is a quantity-tracked variant
    /// that a Shopify sync has linked, and so Shopify reported (or implicitly zeroed) its stock. Anything else is unknown, which
    /// is different from a verified zero.
    /// </summary>
    /// <param name="hasFulfillmentLocations">Whether any fulfillment location is configured.</param>
    /// <param name="facts">What the reader found for the variant.</param>
    /// <returns>The verified available quantity (never negative), or <see langword="null"/> when unknown.</returns>
    public static int? Resolve(bool hasFulfillmentLocations, VariantStockFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (!hasFulfillmentLocations || !facts.IsLinkedToShopify || facts.TrackingMode != TrackingMode.Quantity)
        {
            return null;
        }

        return (int)Math.Max(0L, (long)facts.OnHand - facts.Reserved);
    }
}
