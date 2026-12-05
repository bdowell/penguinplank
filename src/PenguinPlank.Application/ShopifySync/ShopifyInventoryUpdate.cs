using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.ShopifySync;

/// <summary>A linked Shopify inventory item and its connection.</summary>
public sealed record ShopifyInventoryTarget(ShopifySyncConnection Connection, ShopifyStore Store, string InventoryItemId);

/// <summary>Resolves an enabled Shopify connection and an existing variant link.</summary>
public interface IShopifyInventoryTargetStore
{
    Task<Result<ShopifyInventoryTarget>> ResolveAsync(Guid connectionId, Guid variantId, CancellationToken cancellationToken);
}

/// <summary>Writes an available inventory quantity to Shopify using a compare-and-set.</summary>
public interface IShopifyInventoryWriter
{
    Task<Result<IReadOnlyList<ShopifyInventoryAtLocation>>> ReadAvailableAsync(
        ShopifyStore store, string inventoryItemId, CancellationToken cancellationToken);

    Task<Result> SetAvailableAsync(
        ShopifyStore store, string inventoryItemId, string locationId, int expected, int quantity,
        string idempotencyKey, CancellationToken cancellationToken);
}

/// <summary>One Shopify inventory level with its location name.</summary>
public sealed record ShopifyInventoryAtLocation(string LocationId, string LocationName, int Available);
