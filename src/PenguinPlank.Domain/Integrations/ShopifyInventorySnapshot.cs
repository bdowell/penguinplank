using PenguinPlank.Domain.Common;
namespace PenguinPlank.Domain.Integrations;

/// <summary>
/// The available quantity Shopify reported for one inventory item at one Shopify location during the last successful read.
/// </summary>
/// <remarks>
/// Order planning reads these rows, not the local stock balances: local balances move with local sales between syncs, while
/// this row is exactly what Shopify said and when. A row of zero is a verified zero. An item with no row at a location is a
/// missing inventory record, which is not the same thing. Each sync replaces a connection's rows.
/// </remarks>
public class ShopifyInventorySnapshot : Entity
{
    /// <summary>The Shopify connection the quantity was read from.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>The Shopify inventory item global id.</summary>
    public string ShopifyInventoryItemId { get; set; } = string.Empty;

    /// <summary>The Shopify location global id.</summary>
    public string ShopifyLocationId { get; set; } = string.Empty;

    /// <summary>The Shopify location name when the quantity was read.</summary>
    public string LocationName { get; set; } = string.Empty;

    /// <summary>The available quantity Shopify reported. It may be negative when Shopify oversold.</summary>
    public int Available { get; set; }

    /// <summary>
    /// The units Shopify holds for unfulfilled orders at the location, or <see langword="null"/> for a row read before this
    /// was stored. Order planning counts a linked order's committed units only up to this.
    /// </summary>
    public int? Committed { get; set; }

    /// <summary>The units Shopify counts on hand at the location, or <see langword="null"/> for a row read before this was stored.</summary>
    public int? OnHand { get; set; }

    /// <summary>When the quantity was read from Shopify.</summary>
    public DateTimeOffset SyncedAtUtc { get; set; }
}
