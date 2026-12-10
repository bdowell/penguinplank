using PenguinPlank.Domain.Catalog;

namespace PenguinPlank.Application.ShopifySync;

/// <summary>The connection facts the sync needs.</summary>
/// <param name="Id">The connection identifier.</param>
/// <param name="Platform">The platform name.</param>
/// <param name="Account">The store domain.</param>
/// <param name="ApiVersion">The Admin API version.</param>
public sealed record ShopifySyncConnection(Guid Id, string Platform, string Account, string ApiVersion);

/// <summary>A Shopify variant to find locally, with the key the CSV import derives for it.</summary>
/// <param name="ShopifyVariantId">The Shopify variant global id.</param>
/// <param name="ImportKey">The variant External_Key the import flow derives from handle and options.</param>
public sealed record ShopifyVariantLookup(string ShopifyVariantId, string ImportKey);

/// <summary>A local variant found for a Shopify variant.</summary>
/// <param name="ShopifyVariantId">The Shopify variant global id.</param>
/// <param name="VariantId">The local variant.</param>
/// <param name="TrackingMode">The local tracking mode.</param>
public sealed record ResolvedShopifyVariant(string ShopifyVariantId, Guid VariantId, TrackingMode TrackingMode);

/// <summary>A link to store between a local variant and Shopify.</summary>
/// <param name="VariantId">The local variant.</param>
/// <param name="ShopifyVariantId">The Shopify variant global id.</param>
/// <param name="ShopifyInventoryItemId">The Shopify inventory item global id.</param>
public sealed record ShopifyVariantLinkRequest(Guid VariantId, string ShopifyVariantId, string ShopifyInventoryItemId);

/// <summary>One quantity Shopify reported, to keep exactly as read.</summary>
/// <param name="ShopifyInventoryItemId">The Shopify inventory item global id.</param>
/// <param name="ShopifyLocationId">The Shopify location global id.</param>
/// <param name="LocationName">The Shopify location name.</param>
/// <param name="Available">The available quantity Shopify reported.</param>
/// <param name="Committed">The units Shopify holds for unfulfilled orders at the location, or <see langword="null"/> when not read.</param>
/// <param name="OnHand">The units Shopify counts on hand at the location, or <see langword="null"/> when not read.</param>
public sealed record InventorySnapshotRow(string ShopifyInventoryItemId, string ShopifyLocationId, string LocationName, int Available, int? Committed = null, int? OnHand = null);
/// <summary>Reads and writes the local records the Shopify sync owns.</summary>
public interface IShopifySyncStore
{
    /// <summary>Finds the connection, or <see langword="null"/> when it does not exist.</summary>
    /// <param name="connectionId">The connection identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<ShopifySyncConnection?> GetConnectionAsync(Guid connectionId, CancellationToken cancellationToken);

    /// <summary>Finds the local variant of each Shopify variant: by stored link first, then by import key mapping.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="lookups">The variants to find.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>One entry per variant that exists locally; variants not imported yet are absent.</returns>
    Task<IReadOnlyList<ResolvedShopifyVariant>> ResolveVariantsAsync(
        ShopifySyncConnection connection,
        IReadOnlyList<ShopifyVariantLookup> lookups,
        CancellationToken cancellationToken);

    /// <summary>Creates or updates the links so each Shopify variant and each local variant appears once.</summary>
    /// <param name="connectionId">The connection.</param>
    /// <param name="links">The links to store.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of links created or changed.</returns>
    Task<int> UpsertLinksAsync(
        Guid connectionId,
        IReadOnlyList<ShopifyVariantLinkRequest> links,
        CancellationToken cancellationToken);

    /// <summary>Finds or creates the local location mapped to a Shopify location.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="location">The Shopify location.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The local location identifier.</returns>
    Task<Guid> EnsureLocationAsync(
        ShopifySyncConnection connection,
        ShopifyLocation location,
        CancellationToken cancellationToken);

    /// <summary>Reads the current local quantity of each variant at each location; absent pairs have none.</summary>
    /// <param name="variantIds">The variants.</param>
    /// <param name="locationIds">The locations.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<IReadOnlyDictionary<(Guid VariantId, Guid LocationId), int>> GetQuantitiesAsync(
        IReadOnlyCollection<Guid> variantIds,
        IReadOnlyCollection<Guid> locationIds,
        CancellationToken cancellationToken);

    /// <summary>Replaces a connection's stored Shopify quantities with the ones just read, so order planning sees Shopify's numbers and when they were read.</summary>
    /// <param name="connectionId">The connection.</param>
    /// <param name="rows">Every quantity Shopify reported for the linked inventory items.</param>
    /// <param name="syncedAtUtc">When the quantities were read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task ReplaceInventorySnapshotAsync(Guid connectionId, IReadOnlyList<InventorySnapshotRow> rows, DateTimeOffset syncedAtUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the Shopify location the owner chose as the workshop for this connection. When one is chosen, only that
    /// location's stock is written to local stock; other Shopify locations are ignored for stock.
    /// </summary>
    /// <param name="connectionId">The connection.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The Shopify location global id, or <see langword="null"/> when none has been chosen.</returns>
    Task<string?> GetWorkshopShopifyLocationIdAsync(Guid connectionId, CancellationToken cancellationToken);

    /// <summary>
    /// Links a Shopify location to the workshop: an existing mapping of that Shopify location is pointed at the workshop,
    /// otherwise a new one is added. The sync calls it when the store has exactly one Shopify location and none is linked.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="location">The store's only Shopify location.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The Shopify location global id, or <see langword="null"/> when there is no active Workshop location.</returns>
    Task<string?> LinkWorkshopShopifyLocationAsync(ShopifySyncConnection connection, ShopifyLocation location, CancellationToken cancellationToken);
    /// <summary>Updates one Shopify-reported quantity without disturbing other inventory snapshots.</summary>
    Task UpsertInventorySnapshotAsync(Guid connectionId, InventorySnapshotRow row, DateTimeOffset syncedAtUtc, CancellationToken cancellationToken);
}
