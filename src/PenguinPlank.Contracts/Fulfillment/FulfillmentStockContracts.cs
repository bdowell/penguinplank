namespace PenguinPlank.Contracts.Fulfillment;

/// <summary>The workshop as the fulfillment location; <see cref="IsShopifyLocation"/> is false until a Shopify location is chosen for it.</summary>
public sealed record FulfillmentLocationResponse(Guid LocationId, string Name, bool IsShopifyLocation = true);

/// <summary>
/// The Shopify quantity of one variant at the workshop's Shopify location. <see cref="AvailableQuantity"/> is absent when it
/// cannot be verified, and <see cref="UnknownReason"/> then names why: WorkshopNotLinkedToShopify, NoInventorySynced,
/// VariantNotLinked, SerializedTracking or NoInventoryRecord. A reported zero is 0 with no reason.
/// <see cref="UnitsAtOtherShopifyLocations"/> counts units Shopify lists elsewhere, which are not counted.
/// </summary>
public sealed record FulfillmentStockItemResponse(Guid VariantId, int? AvailableQuantity, string? UnknownReason = null, DateTimeOffset? SyncedAtUtc = null, int UnitsAtOtherShopifyLocations = 0);

/// <summary>Shopify quantities for a set of variants at the selected locations.</summary>
public sealed record FulfillmentStockResponse(
    IReadOnlyList<FulfillmentLocationResponse> Locations,
    IReadOnlyList<FulfillmentStockItemResponse> Items);
