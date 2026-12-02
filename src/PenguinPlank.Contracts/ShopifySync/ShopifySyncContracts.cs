namespace PenguinPlank.Contracts.ShopifySync;

/// <summary>The request body of a manual Shopify sync.</summary>
public sealed record ShopifySyncContract
{
    /// <summary>The unit of measure for variants the import creates. Defaults to <c>each</c> when absent.</summary>
    public string? UnitOfMeasure { get; init; }
}

/// <summary>The outcome of a manual Shopify sync.</summary>
public sealed record ShopifySyncResponse
{
    /// <summary>The import preview holding the catalog changes to review and apply.</summary>
    public required Guid PreviewId { get; init; }

    /// <summary>The products read from Shopify.</summary>
    public required int ProductsFetched { get; init; }

    /// <summary>The variants read from Shopify.</summary>
    public required int VariantsFetched { get; init; }

    /// <summary>The links created or changed between local and Shopify variants.</summary>
    public required int VariantsLinked { get; init; }

    /// <summary>The local balances changed to match Shopify.</summary>
    public required int StockLevelsUpdated { get; init; }

    /// <summary>The variants not in the catalog yet; apply the preview, then sync again.</summary>
    public required int VariantsAwaitingImport { get; init; }

    /// <summary>The serialized variants, whose stock is tracked by piece and not synced.</summary>
    public required int SerializedVariantsSkipped { get; init; }

    /// <summary>The stock updates that failed; each is queued as a sync exception.</summary>
    public required int FailedCount { get; init; }

    /// <summary>The last time a sync finished without failures, or absent when none has.</summary>
    public DateTimeOffset? LastSuccessfulSyncUtc { get; init; }
}

/// <summary>The Shopify sync status of a connection.</summary>
public sealed record ShopifySyncStatusResponse
{
    /// <summary>The connection.</summary>
    public required Guid ConnectionId { get; init; }

    /// <summary>The last time a sync finished without failures, or absent when none has.</summary>
    public DateTimeOffset? LastSuccessfulSyncUtc { get; init; }
}
