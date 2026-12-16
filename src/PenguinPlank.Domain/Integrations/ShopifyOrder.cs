using PenguinPlank.Domain.Common;
namespace PenguinPlank.Domain.Integrations;

/// <summary>Where the remaining work of a Shopify order is assigned to be fulfilled.</summary>
public enum ShopifyOrderLocation
{
    /// <summary>All remaining items are assigned to the workshop's Shopify location.</summary>
    Workshop = 0,

    /// <summary>No remaining item is assigned to the workshop; the order is fulfilled elsewhere and is not planned here.</summary>
    Elsewhere = 1,

    /// <summary>Some remaining items are assigned to the workshop and some elsewhere; only the workshop's items are planned.</summary>
    Mixed = 2,

    /// <summary>Fulfillment orders could not be read, so the assigned location is not verified.</summary>
    Unverified = 3,
}

/// <summary>The owner's decision about an unlinked Shopify order that looks like a Faire order.</summary>
public enum ShopifyDuplicateDecision
{
    /// <summary>No decision yet.</summary>
    None = 0,

    /// <summary>The owner confirmed it is a separate order, so it is planned as Shopify demand.</summary>
    Separate = 1,
}

/// <summary>Why a Shopify order left active planning.</summary>
public enum ShopifyOrderClosure
{
    /// <summary>It is still open.</summary>
    Open = 0,

    /// <summary>Shopify reports it fulfilled.</summary>
    Fulfilled = 1,

    /// <summary>Shopify reports it cancelled.</summary>
    Cancelled = 2,

    /// <summary>It was closed or archived in Shopify, or is no longer returned as open.</summary>
    Closed = 3,
}

/// <summary>
/// A Shopify order read from the workshop's Shopify connection, kept as a local snapshot for planning. The snapshot is only
/// replaced by a complete, successful read. Rows are never deleted: an order that is fulfilled or cancelled stays with its
/// closure, so batches made for it keep their order.
/// </summary>
public class ShopifyOrder : VersionedEntity
{
    /// <summary>Gets or sets the Shopify connection.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>Gets or sets the Shopify order global id.</summary>
    public string ShopifyOrderId { get; set; } = string.Empty;

    /// <summary>Gets or sets the order name, for example "#1042".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the customer's display name, read only when Shopify allows it; <see langword="null"/> when unavailable.</summary>
    public string? CustomerName { get; set; }

    /// <summary>Gets or sets when the order was placed in Shopify.</summary>
    public DateTimeOffset OrderedAtUtc { get; set; }

    /// <summary>Gets or sets Shopify's payment status, for example "PAID" or "PENDING".</summary>
    public string? FinancialStatus { get; set; }

    /// <summary>Gets or sets Shopify's fulfillment status, for example "UNFULFILLED" or "PARTIALLY_FULFILLED".</summary>
    public string? FulfillmentStatus { get; set; }

    /// <summary>Gets or sets the order's tags, comma separated.</summary>
    public string? Tags { get; set; }

    /// <summary>Gets or sets the sales channel or app the order came from.</summary>
    public string? SourceName { get; set; }

    /// <summary>Gets or sets the earliest explicit fulfill-by date Shopify gives for the workshop's remaining items.</summary>
    public DateTimeOffset? FulfillByUtc { get; set; }

    /// <summary>Gets or sets the ship-by date the owner entered for planning, used when Shopify gives none.</summary>
    public DateOnly? PlanningShipBy { get; set; }

    /// <summary>Gets or sets where the remaining work is assigned.</summary>
    public ShopifyOrderLocation Location { get; set; }

    /// <summary>Gets or sets the fulfillment hold reasons on the workshop's work, or <see langword="null"/>.</summary>
    public string? HoldReason { get; set; }

    /// <summary>Gets or sets the owner's decision when the order looks like a Faire order.</summary>
    public ShopifyDuplicateDecision DuplicateDecision { get; set; }

    /// <summary>Gets or sets why the order left planning, or <see cref="ShopifyOrderClosure.Open"/>.</summary>
    public ShopifyOrderClosure Closure { get; set; }

    /// <summary>Gets or sets when the order left planning.</summary>
    public DateTimeOffset? ClosedAtUtc { get; set; }

    /// <summary>Gets or sets when a successful read last saw the order open.</summary>
    public DateTimeOffset LastSeenAtUtc { get; set; }
}

/// <summary>One line of a Shopify order snapshot.</summary>
public class ShopifyOrderLine : VersionedEntity
{
    /// <summary>Gets or sets the local order.</summary>
    public Guid ShopifyOrderRecordId { get; set; }

    /// <summary>Gets or sets the Shopify line item global id.</summary>
    public string ShopifyLineItemId { get; set; } = string.Empty;

    /// <summary>Gets or sets the line's position in the order.</summary>
    public int Position { get; set; }

    /// <summary>Gets or sets the product title at the time of the order.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the variant title at the time of the order.</summary>
    public string? VariantTitle { get; set; }

    /// <summary>Gets or sets the SKU at the time of the order.</summary>
    public string? Sku { get; set; }

    /// <summary>Gets or sets the Shopify variant global id, or <see langword="null"/> for a custom item.</summary>
    public string? ShopifyVariantId { get; set; }

    /// <summary>Gets or sets the catalog variant linked to <see cref="ShopifyVariantId"/> by the Shopify sync.</summary>
    public Guid? LinkedVariantId { get; set; }

    /// <summary>Gets or sets the catalog variant the owner chose; it takes precedence and survives refreshes.</summary>
    public Guid? ManualVariantId { get; set; }

    /// <summary>Gets or sets the units ordered, excluding refunded and removed units.</summary>
    public int CurrentQuantity { get; set; }

    /// <summary>Gets or sets the unfulfilled units assigned to the workshop.</summary>
    public int RemainingAtWorkshop { get; set; }

    /// <summary>Gets or sets the unfulfilled units assigned to another location.</summary>
    public int RemainingElsewhere { get; set; }

    /// <summary>Gets the catalog variant the line plans as: the owner's choice, else the Shopify link.</summary>
    public Guid? VariantId => ManualVariantId ?? LinkedVariantId;
}

/// <summary>The outcome of the last Shopify order reads for a connection.</summary>
public class ShopifyOrderSyncState : Entity
{
    /// <summary>Gets or sets the Shopify connection.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>Gets or sets when a complete read last succeeded.</summary>
    public DateTimeOffset? LastSuccessAtUtc { get; set; }

    /// <summary>Gets or sets when a read was last attempted.</summary>
    public DateTimeOffset? LastAttemptAtUtc { get; set; }

    /// <summary>Gets or sets why the last attempt failed, or <see langword="null"/> when it succeeded.</summary>
    public string? LastError { get; set; }

    /// <summary>Gets or sets a note about the last successful read, for example that locations could not be verified.</summary>
    public string? LastNote { get; set; }
}
