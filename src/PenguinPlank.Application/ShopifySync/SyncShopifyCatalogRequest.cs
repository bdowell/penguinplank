namespace PenguinPlank.Application.ShopifySync;

/// <summary>A manual Shopify sync request.</summary>
/// <param name="ConnectionId">The Shopify connection to read.</param>
/// <param name="UnitOfMeasure">The unit of measure for variants the import creates.</param>
public sealed record SyncShopifyCatalogRequest(Guid ConnectionId, string? UnitOfMeasure);

/// <summary>The outcome of a manual Shopify sync.</summary>
/// <param name="PreviewId">The import preview holding the catalog changes for the Owner to review and apply.</param>
/// <param name="ProductsFetched">The products read from Shopify.</param>
/// <param name="VariantsFetched">The variants read from Shopify.</param>
/// <param name="VariantsLinked">The links created or changed between local and Shopify variants.</param>
/// <param name="StockLevelsUpdated">The local balances changed to match Shopify.</param>
/// <param name="VariantsAwaitingImport">The variants not in the catalog yet; apply the preview, then sync again.</param>
/// <param name="SerializedVariantsSkipped">The serialized variants, whose stock is tracked by piece and not synced.</param>
/// <param name="FailedCount">The stock updates that failed; each is queued as a sync exception.</param>
/// <param name="LastSuccessfulSyncUtc">The last time a sync finished without failures.</param>
public sealed record ShopifySyncResult(
    Guid PreviewId,
    int ProductsFetched,
    int VariantsFetched,
    int VariantsLinked,
    int StockLevelsUpdated,
    int VariantsAwaitingImport,
    int SerializedVariantsSkipped,
    int FailedCount,
    DateTimeOffset? LastSuccessfulSyncUtc);
