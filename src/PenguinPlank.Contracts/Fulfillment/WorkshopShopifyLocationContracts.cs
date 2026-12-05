namespace PenguinPlank.Contracts.Fulfillment;

/// <summary>A Shopify location the sync has seen, and whether it is the workshop.</summary>
/// <param name="ConnectionId">The Shopify connection.</param>
/// <param name="ShopifyLocationId">The Shopify location global id.</param>
/// <param name="Name">The Shopify location name.</param>
/// <param name="IsWorkshop">Whether this Shopify location is the workshop.</param>
/// <param name="UnitsReported">The units Shopify reported at this location at the last sync.</param>
public sealed record ShopifyLocationChoiceResponse(Guid ConnectionId, string ShopifyLocationId, string Name, bool IsWorkshop, int UnitsReported);

/// <summary>The owner's choice of the Shopify location that is the workshop.</summary>
/// <param name="ConnectionId">The Shopify connection.</param>
/// <param name="ShopifyLocationId">The Shopify location global id.</param>
public sealed record SetWorkshopShopifyLocationContract(Guid ConnectionId, string? ShopifyLocationId);
