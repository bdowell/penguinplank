namespace PenguinPlank.Contracts.Fulfillment;

/// <summary>A location selected for fulfillment; <see cref="IsShopifyLocation"/> is false when Shopify reports nothing for it.</summary>
public sealed record FulfillmentLocationResponse(Guid LocationId, string Name, bool IsShopifyLocation = true);

/// <summary>
/// The Shopify quantity of one variant at the selected locations. <see cref="AvailableQuantity"/> is absent when it cannot be
/// verified, and <see cref="UnknownReason"/> then names why: NoLocationsSelected, SelectedLocationsNotInShopify,
/// NoInventorySynced, VariantNotLinked, SerializedTracking or NoInventoryRecord. A reported zero is 0 with no reason.
/// </summary>
public sealed record FulfillmentStockItemResponse(Guid VariantId, int? AvailableQuantity, string? UnknownReason = null, DateTimeOffset? SyncedAtUtc = null);

/// <summary>Shopify quantities for a set of variants at the selected locations.</summary>
public sealed record FulfillmentStockResponse(
    IReadOnlyList<FulfillmentLocationResponse> Locations,
    IReadOnlyList<FulfillmentStockItemResponse> Items);
