namespace PenguinPlank.Domain.Common;

/// <summary>
/// Stable catalog of Phase A business error codes.
/// </summary>
/// <remarks>
/// <para>
/// Each member identifies an expected business failure. Values are carried by
/// <see cref="Result"/> and <see cref="Result{T}"/> and are later mapped to RFC
/// ProblemDetails responses at the API boundary (requirement A1 / 4.8). Because
/// a code becomes part of the public API error contract, the explicit numeric
/// values assigned here are <b>stable</b>: never renumber an existing member and
/// never reuse a retired value. Add new members with the next unused value.
/// </para>
/// <para>
/// These codes describe <em>expected</em> outcomes only. Unexpected failures and
/// violated programming assumptions are signalled with exceptions, not with a
/// code (coding-standards §6).
/// </para>
/// </remarks>
public enum ErrorCode
{
    /// <summary>No error. Reserved for the success state; never carried by a failure.</summary>
    None = 0,

    /// <summary>
    /// A requested value failed input validation (for example a missing required
    /// field or a malformed value) in a way not covered by a more specific code.
    /// </summary>
    Validation = 1,

    /// <summary>
    /// A ProductVariant SKU collides with an existing ProductVariant SKU
    /// (requirement R01 / 1.2). Maps to a conflict response.
    /// </summary>
    DuplicateSku = 2,

    /// <summary>
    /// A ProductPiece business piece code collides with an existing piece code
    /// (requirement R01 / 1.7). Maps to a conflict response.
    /// </summary>
    DuplicatePieceCode = 3,

    /// <summary>
    /// A new transaction was attempted against archived Product, ProductVariant,
    /// or ProductPiece master data (requirement R01 / 1.8). Existing historical
    /// references remain readable; the new transaction is rejected.
    /// </summary>
    ArchivedRecord = 4,

    /// <summary>
    /// A dimension was negative, exceeded the allowed decimal precision, or was
    /// supplied without an explicit unit (requirement R01 / 1.3, 1.4).
    /// </summary>
    InvalidDimension = 5,

    /// <summary>
    /// A wood-composition proportion fell outside the inclusive 0–100 range
    /// (requirement R01 / 1.5, R10 / 2.2).
    /// </summary>
    InvalidProportion = 6,

    /// <summary>
    /// A ProductVariant tracking-mode change was rejected because stock history
    /// exists and no designed migration applies (requirement R01 / 1.13).
    /// </summary>
    TrackingModeLocked = 7,

    /// <summary>
    /// A mutating command reused an existing Idempotency_Key with a changed
    /// payload hash (requirement A4 / 6.3). Maps to a conflict response.
    /// </summary>
    IdempotencyConflict = 8,

    /// <summary>
    /// An edit targeted a stale Row_Version via <c>If-Match</c>
    /// (requirement A4 / 6.6). The edit is refused rather than silently
    /// overwriting newer state; the caller is prompted to refresh and retry.
    /// </summary>
    StaleVersion = 9,

    /// <summary>
    /// A media upload was rejected by validation (for example an unsupported
    /// content type, a signature mismatch, or an exceeded size bound).
    /// </summary>
    UploadRejected = 10,

    /// <summary>
    /// The authenticated actor is not permitted to perform the requested
    /// operation. Maps to a forbidden response.
    /// </summary>
    Forbidden = 11,

    /// <summary>
    /// An external-platform entity mapping conflicts with an existing mapping,
    /// for example a duplicate platform/account/external-id association
    /// (requirement R11 / 3.4).
    /// </summary>
    MappingConflict = 12,

    /// <summary>
    /// A catalog CSV import file was rejected as a whole, for example because of its encoding,
    /// size, record count, column count, field length, or missing required columns.
    /// </summary>
    ImportFileRejected = 13,

    /// <summary>
    /// An import preview does not exist, or it has expired and its content was purged.
    /// </summary>
    ImportPreviewNotFound = 14,

    /// <summary>
    /// An import preview no longer matches the current catalog and must be regenerated.
    /// </summary>
    ImportStalePreview = 15,

    /// <summary>
    /// Applying an import preview was rejected because a precondition failed.
    /// </summary>
    ImportApplyRejected = 16,

    /// <summary>
    /// An import preview was already applied. Maps to a conflict response.
    /// </summary>
    ImportAlreadyApplied = 17,

    /// <summary>
    /// The addressed record does not exist (for example an unknown integration connection or sync
    /// exception). Maps to a not-found response.
    /// </summary>
    NotFound = 18,

    /// <summary>
    /// A stock decrement or reservation would exceed the available quantity (Phase B inventory).
    /// Maps to a conflict response.
    /// </summary>
    InsufficientStock = 19,

    /// <summary>
    /// A serialized ProductPiece is not available for the requested operation, for example because
    /// it is already sold, reserved or otherwise not in a sellable state. Maps to a conflict response.
    /// </summary>
    SerializedPieceUnavailable = 20,

    /// <summary>
    /// An allocation would exceed the quantity available to allocate. Maps to a conflict response.
    /// </summary>
    AllocationExceedsAvailability = 21,

    /// <summary>
    /// A requested lifecycle state transition is not permitted from the current state.
    /// Maps to a conflict response.
    /// </summary>
    IllegalStateTransition = 22,

    /// <summary>
    /// An operation was attempted before a required wait period elapsed. Maps to a conflict response.
    /// </summary>
    WaitPeriodActive = 23,

    /// <summary>
    /// A required disposition (for example of produced or remaining pieces) was not fully supplied.
    /// Maps to a bad-request response.
    /// </summary>
    DispositionIncomplete = 24,

    /// <summary>
    /// A production batch was already completed and cannot be completed again.
    /// Maps to a conflict response.
    /// </summary>
    BatchAlreadyCompleted = 25,

    /// <summary>
    /// An operation targeted an event that is already closed. Maps to a conflict response.
    /// </summary>
    EventClosed = 26,

    /// <summary>
    /// An event cannot proceed because a stock variance remains unresolved.
    /// Maps to a conflict response.
    /// </summary>
    VarianceUnresolved = 27,

    /// <summary>
    /// A return quantity exceeds the quantity originally sold. Maps to a bad-request response.
    /// </summary>
    ReturnExceedsSoldQuantity = 28,

    /// <summary>
    /// A sale was already reversed and cannot be reversed again. Maps to a conflict response.
    /// </summary>
    SaleAlreadyReversed = 29,

    /// <summary>
    /// A Shopify request failed or was refused. Maps to a bad-gateway response.
    /// </summary>
    ShopifySyncFailed = 30,

    /// <summary>
    /// A product in an order already has a batch in progress for that order. Maps to a conflict response.
    /// </summary>
    OrderItemInProduction = 31,

    /// <summary>
    /// Publishing is turned off by configuration, so no call to the platform is made. Maps to a
    /// conflict response. Not retryable until the publishing flag changes.
    /// </summary>
    PublishingDisabled = 32,

    /// <summary>
    /// The platform connection is not Active (it needs renewal or attention), so the operation is
    /// refused. Maps to a conflict response. Not retryable until the connection is Active again.
    /// </summary>
    ConnectionNotActive = 33,

    /// <summary>
    /// An approval no longer matches the content it approved and cannot be used to publish.
    /// Maps to a conflict response. The approval must be reviewed and given again.
    /// </summary>
    ApprovalInvalidated = 34,

    /// <summary>
    /// The platform posting quota is exhausted, or it could not be read. Maps to a
    /// too-many-requests response. Not retryable until the quota window resets.
    /// </summary>
    QuotaExhausted = 35,

    /// <summary>
    /// The platform permanently rejected the content itself. Maps to an unprocessable-entity
    /// response. Not retried automatically, because the same call would fail again.
    /// </summary>
    PlatformRejected = 36,

    /// <summary>
    /// It is uncertain whether a post was made, so the job needs review before any retry to avoid a
    /// duplicate post. Maps to a conflict response. Not retried automatically.
    /// </summary>
    ReconciliationRequired = 37,
}
