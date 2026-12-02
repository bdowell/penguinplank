namespace PenguinPlank.Contracts.Sales;

/// <summary>
/// The request body of <c>POST /api/v1/events/{id}/reconciliation/count</c>. The request needs an
/// <c>Idempotency-Key</c> header, which does not travel in the body.
/// </summary>
public sealed record EventCountContract
{
    /// <summary>The variant counted. Required.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>The counted whole-unit quantity at the Event Location. Required; zero is a valid count.</summary>
    public int? CountedQuantity { get; init; }
}

/// <summary>
/// The request body of <c>POST /api/v1/events/{id}/reconciliation/resolve-variance</c>. The request needs an
/// <c>Idempotency-Key</c> header, which does not travel in the body.
/// </summary>
public sealed record ResolveVarianceContract
{
    /// <summary>The variant whose variance is resolved. Required.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>The piece corrected. Required for a serialized variant.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The Owner's non-empty reason. Required.</summary>
    public string? Reason { get; init; }
}

/// <summary>One variant's reconciliation line. It has no cost or profit field.</summary>
public sealed record EventReconciliationLineResponse
{
    /// <summary>The variant.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The variant name or SKU.</summary>
    public string? Label { get; init; }

    /// <summary>The opening quantity at the Event Location.</summary>
    public required int OpeningQuantity { get; init; }

    /// <summary>Signed receipts.</summary>
    public required int Receipts { get; init; }

    /// <summary>Signed transfers in.</summary>
    public required int TransfersIn { get; init; }

    /// <summary>Signed returns restocked at the Event Location.</summary>
    public required int RestockedReturns { get; init; }

    /// <summary>Signed sales (negative).</summary>
    public required int Sales { get; init; }

    /// <summary>Signed transfers out (negative).</summary>
    public required int TransfersOut { get; init; }

    /// <summary>Signed donations (negative).</summary>
    public required int Donations { get; init; }

    /// <summary>Signed damage write-offs (negative).</summary>
    public required int Damage { get; init; }

    /// <summary>Signed corrections, including approved variance resolutions.</summary>
    public required int Corrections { get; init; }

    /// <summary>The expected ending quantity.</summary>
    public required int ExpectedEndingQuantity { get; init; }

    /// <summary>The counted ending quantity. Null until counted.</summary>
    public int? CountedQuantity { get; init; }

    /// <summary>Counted minus expected. Null until counted. For a resolved line, the variance the Owner approved.</summary>
    public int? Variance { get; init; }

    /// <summary>Whether the nonzero variance has an Owner-approved resolution.</summary>
    public required bool IsResolved { get; init; }

    /// <summary>Whether an ending count is still needed before the Event can close.</summary>
    public required bool RequiresCount { get; init; }

    /// <summary>The Owner's reason for the resolution, when resolved.</summary>
    public string? ResolutionReason { get; init; }
}

/// <summary>Stock still held at the Event Location, to return or dispose of.</summary>
public sealed record EventRemainingStockResponse
{
    /// <summary>The variant.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The variant name or SKU.</summary>
    public string? Label { get; init; }

    /// <summary>The whole-unit quantity held.</summary>
    public required int Quantity { get; init; }

    /// <summary>The pieces held, for a serialized variant.</summary>
    public required IReadOnlyList<Guid> PieceIds { get; init; }
}

/// <summary>An Event's reconciliation. Staff and Owner receive the same shape, which carries no cost or profit field.</summary>
public sealed record EventReconciliationResponse
{
    /// <summary>The Event.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The Event status, for example <c>InProgress</c> or <c>Closed</c>.</summary>
    public required string Status { get; init; }

    /// <summary>The reconciliation record. Null before the first count.</summary>
    public Guid? ReconciliationId { get; init; }

    /// <summary>Whether the Event is in progress and every count and resolution the close needs is in place.</summary>
    public required bool CanClose { get; init; }

    /// <summary>The per-variant lines.</summary>
    public required IReadOnlyList<EventReconciliationLineResponse> Lines { get; init; }

    /// <summary>The quantities still at the Event Location. Closing leaves them unchanged.</summary>
    public required IReadOnlyList<EventRemainingStockResponse> RemainingStock { get; init; }
}
