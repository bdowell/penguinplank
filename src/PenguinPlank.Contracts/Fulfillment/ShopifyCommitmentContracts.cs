namespace PenguinPlank.Contracts.Fulfillment;

/// <summary>
/// Units of one variant that Shopify committed to a linked order, limited to Shopify's committed and on-hand counts at the
/// workshop. <see cref="CountedFromSyncAtUtc"/> is when those counts were synced; it matches the stock read's sync time
/// when both come from the same snapshot.
/// </summary>
public sealed record ShopifyCommittedUnitsResponse(Guid VariantId, int Quantity, DateTimeOffset? CountedFromSyncAtUtc = null);

/// <summary>
/// The stock Shopify committed to one Faire order through its linked Shopify order. When <see cref="IsVerified"/> is false the
/// commitment is unknown: <see cref="UnknownReason"/> is ShopifyUnavailable, ReadFailed, OrderNotFound, OrderAmbiguous,
/// ReferenceNotSearchable, ChangedSinceSync or NoInventoryRecord, and <see cref="Detail"/> says what to do.
/// </summary>
public sealed record ShopifyOrderCommitmentResponse(
    Guid FaireOrderId,
    bool IsVerified,
    string? UnknownReason,
    string? Detail,
    IReadOnlyList<ShopifyCommittedUnitsResponse> Units);

/// <summary>The commitments of the requested Faire orders that are linked to Shopify orders.</summary>
public sealed record ShopifyCommitmentsResponse(IReadOnlyList<ShopifyOrderCommitmentResponse> Orders);
