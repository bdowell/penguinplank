using PenguinPlank.Domain.Common;
namespace PenguinPlank.Domain.Wholesale;
/// <summary>
/// An order cataloged from a marketplace packing slip (Faire or Etsy), without reserving inventory. Both channels share
/// one order workflow; <see cref="Source"/> says where the order came from.
/// </summary>
public sealed class FaireOrder : VersionedEntity
{
    /// <summary>Gets or sets the marketplace the order came from. Order numbers are unique within a source.</summary>
    public OrderSource Source { get; set; } = OrderSource.Faire;

    public string OrderNumber { get; set; } = string.Empty;
    public DateOnly OrderDate { get; set; }
    public DateOnly ShipDate { get; set; }

    /// <summary>
    /// Gets or sets the Shopify order this Faire order was entered as, for example "#1042", or <see langword="null"/> when
    /// it is not linked. A linked pair is one customer demand.
    /// </summary>
    public string? ShopifyOrderReference { get; set; }

    /// <summary>Gets or sets when the order was marked shipped; an order is open until then.</summary>
    public DateTimeOffset? ShippedAtUtc { get; set; }

    /// <summary>Gets or sets the retailer (store) that placed the order, or <see langword="null"/> when unknown.</summary>
    public string? RetailerName { get; set; }

    /// <summary>
    /// Gets or sets whether the owner entered or corrected <see cref="RetailerName"/> by hand, so a reimported packing slip
    /// keeps it unless the owner asks to replace it.
    /// </summary>
    public bool RetailerNameSetManually { get; set; }
}
/// <summary>A slip line with an explicitly reviewed optional catalog mapping.</summary>
public sealed class FaireOrderLine : VersionedEntity
{
    public Guid FaireOrderId { get; set; }
    public int Position { get; set; }
    public string? Sku { get; set; }
    public string Description { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public Guid? VariantId { get; set; }

    /// <summary>
    /// Gets or sets when the owner confirmed a match whose catalog SKU differs from the slip SKU. Changing the match clears it.
    /// </summary>
    public DateTimeOffset? MatchVerifiedAtUtc { get; set; }
}

/// <summary>The outcome of the last Faire API order synchronization.</summary>
public sealed class FaireOrderSyncState : Entity
{
    /// <summary>Gets or sets when a complete synchronization last succeeded.</summary>
    public DateTimeOffset? LastSuccessfulSyncUtc { get; set; }

    /// <summary>Gets or sets when a synchronization was last attempted.</summary>
    public DateTimeOffset? LastAttemptUtc { get; set; }

    /// <summary>Gets or sets why the last attempt failed, or <see langword="null"/> when it succeeded.</summary>
    public string? LastErrorMessage { get; set; }

    /// <summary>Gets or sets when the last error occurred.</summary>
    public DateTimeOffset? LastErrorAtUtc { get; set; }
}
