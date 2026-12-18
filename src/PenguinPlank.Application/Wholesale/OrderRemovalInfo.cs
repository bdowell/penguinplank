namespace PenguinPlank.Application.Wholesale;

/// <summary>
/// Represents the planning impact for a single product variant when removing or excluding an order.
/// </summary>
/// <param name="VariantId">The unique identifier of the product variant.</param>
/// <param name="Sku">The SKU of the product variant.</param>
/// <param name="Name">The display name of the product variant.</param>
/// <param name="Units">The quantity of this variant in the order lines.</param>
public sealed record VariantImpact(
    Guid VariantId,
    string Sku,
    string Name,
    int Units);

/// <summary>
/// Contains all information needed to display order removal or exclusion UI.
/// Shows whether an order can be safely removed and what production impact it has.
/// </summary>
/// <param name="CanRemove">True if the order has no workshop or fulfillment history and can be removed.</param>
/// <param name="HasWorkshopHistory">True if ProductionPlans or ProductionBatches reference this order.</param>
/// <param name="HasFulfillmentHistory">True if ShippedAtUtc is set or a Shopify link exists.</param>
/// <param name="IsExcluded">True if the order is currently excluded from production planning.</param>
/// <param name="Marketplace">The marketplace source: "Faire", "Etsy", or "Willaphant".</param>
/// <param name="OrderNumber">The external order number from the marketplace.</param>
/// <param name="AffectedUnits">The total quantity of units across all order lines.</param>
/// <param name="AffectedVariants">Detailed breakdown of units by product variant.</param>
public sealed record OrderRemovalInfo(
    bool CanRemove,
    bool HasWorkshopHistory,
    bool HasFulfillmentHistory,
    bool IsExcluded,
    string Marketplace,
    string OrderNumber,
    int AffectedUnits,
    IReadOnlyList<VariantImpact> AffectedVariants);
