namespace PenguinPlank.Contracts.ShopifySync;

/// <summary>One Shopify location at which a variant is stocked.</summary>
public sealed record ShopifyInventoryLocationResponse(string Id, string Name, int Available);

/// <summary>The current Shopify locations and available quantities for a variant.</summary>
public sealed record ShopifyInventoryResponse(IReadOnlyList<ShopifyInventoryLocationResponse> Locations);

/// <summary>A reviewed absolute available quantity for a Shopify location.</summary>
public sealed record ShopifyInventoryUpdateContract
{
    public required string LocationId { get; init; }
    public required int ExpectedQuantity { get; init; }
    public required int Quantity { get; init; }
}

/// <summary>Whether the successful Shopify update was followed by a successful local refresh.</summary>
public sealed record ShopifyInventoryUpdateResponse(bool LocalInventoryRefreshed);
