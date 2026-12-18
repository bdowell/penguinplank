namespace PenguinPlank.Contracts.Wholesale;

/// <summary>
/// One imported order line and its reviewed catalog mapping. <c>ProductDescription</c> is the matched product name and its
/// wood, such as "Bread Board â€” Cherry". <c>MatchedSku</c> is the matched variant's SKU. <c>SkuVariantId</c> and
/// <c>SkuVariantLabel</c> name the catalog variant whose SKU equals the slip SKU, when one exists. <c>MatchVerified</c> is
/// true once the owner confirmed a match whose SKU differs from the slip.
/// </summary>
public sealed record FaireOrderLineResponse(
    Guid Id,
    string? Sku,
    string Description,
    int Quantity,
    decimal UnitPrice,
    Guid? VariantId,
    string? VariantLabel,
    string ETag,
    string? ProductDescription = null,
    string? MatchedSku = null,
    Guid? SkuVariantId = null,
    string? SkuVariantLabel = null,
    bool MatchVerified = false);

/// <summary>
/// An imported Faire or Etsy order. <c>ETag</c> versions the order's own fields; <c>ShopifyOrderReference</c> is the Shopify
/// order a Faire order was entered as (Etsy orders are never linked); <c>ShippedAtUtc</c> is set once it has shipped, so an
/// order without it is open; <c>Source</c> is "Faire" or "Etsy". <c>IsExcluded</c> indicates whether the order is excluded
/// from production planning demand; excluded orders remain visible in All Orders but are hidden from planning queries.
/// </summary>
public sealed record FaireOrderResponse(
    Guid Id,
    string OrderNumber,
    DateOnly OrderDate,
    DateOnly ShipDate,
    IReadOnlyList<FaireOrderLineResponse> Lines,
    string ETag = "",
    string? ShopifyOrderReference = null,
    DateTimeOffset? ShippedAtUtc = null,
    string? RetailerName = null,
    bool RetailerNameSetManually = false,
    string Source = "Faire",
    bool IsExcluded = false);

/// <summary>Sets the retailer name of an order by hand; a blank name clears it so a later import can fill it.</summary>
public sealed record FaireRetailerNameContract(string? RetailerName);

/// <summary>
/// The deadline of one open customer order, visible to every signed-in role: no prices, lines or Owner-only links.
/// </summary>
/// <param name="OrderId">The stored order.</param>
/// <param name="Channel">The sales channel, for example "Faire".</param>
/// <param name="OrderNumber">The channel's order number.</param>
/// <param name="RetailerName">The retailer, or <see langword="null"/> when unknown.</param>
/// <param name="ShipDate">The ship-by date.</param>
/// <param name="OrderedUnits">The units ordered.</param>
public sealed record OrderDeadlineResponse(Guid OrderId, string Channel, string OrderNumber, string? RetailerName, DateOnly ShipDate, int OrderedUnits);

/// <summary>A reviewed product variant selection.</summary>
public sealed record FaireLineMappingContract(Guid VariantId);

/// <summary>An imported order identity.</summary>
public sealed record FaireImportResponse(Guid Id, bool AlreadyCataloged = false, bool RetailerNameUpdated = false);

/// <summary>The Shopify order a Faire order was entered as, for example "#1042"; blank removes the link.</summary>
public sealed record FaireShopifyLinkContract(string? ShopifyOrderReference);

/// <summary>Whether the order has shipped; false reopens it.</summary>
public sealed record FaireOrderStatusContract(bool Shipped);

/// <summary>The result of refreshing Faire orders from the API.</summary>
/// <param name="NewOrders">The count of new orders imported.</param>
/// <param name="UpdatedOrders">The count of existing orders updated.</param>
public sealed record FaireOrderRefreshResponse(int NewOrders, int UpdatedOrders);

/// <summary>Synchronization status for Faire order sync.</summary>
/// <param name="LastSuccessfulSyncUtc">When the last successful sync completed.</param>
/// <param name="LastAttemptUtc">When a sync was last attempted.</param>
/// <param name="LastErrorMessage">The last error message, if any.</param>
public sealed record FaireOrderSyncStatusResponse(
    DateTimeOffset? LastSuccessfulSyncUtc,
    DateTimeOffset? LastAttemptUtc,
    string? LastErrorMessage);

/// <summary>Request to exclude an order from production planning.</summary>
/// <param name="Reason">Optional explanation for why the order is being excluded.</param>
public sealed record ExcludeOrderRequest(string? Reason);
/// <summary>Removal eligibility and planning impact for one order.</summary>
/// <param name="CanRemove">Whether the order can be fully deleted.</param>
/// <param name="HasWorkshopHistory">Whether the order is linked to production plans or batches.</param>
/// <param name="HasFulfillmentHistory">Whether the order has been shipped or linked to Shopify.</param>
/// <param name="IsExcluded">Whether the order is currently excluded from planning.</param>
/// <param name="Marketplace">The sales channel (e.g., "Faire", "Etsy", "Willaphant").</param>
/// <param name="OrderNumber">The marketplace order number.</param>
/// <param name="AffectedUnits">Total units across all lines.</param>
/// <param name="AffectedVariants">List of variants and their quantities.</param>
public sealed record OrderRemovalInfoResponse(
    bool CanRemove,
    bool HasWorkshopHistory,
    bool HasFulfillmentHistory,
    bool IsExcluded,
    string Marketplace,
    string OrderNumber,
    int AffectedUnits,
    IReadOnlyList<VariantImpactResponse> AffectedVariants);

/// <summary>Planning impact for one product variant.</summary>
/// <param name="VariantLabel">Display label for the variant.</param>
/// <param name="Quantity">Number of units ordered.</param>
public sealed record VariantImpactResponse(string VariantLabel, int Quantity);
