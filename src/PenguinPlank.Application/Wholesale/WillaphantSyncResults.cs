namespace PenguinPlank.Application.Wholesale;

/// <summary>The outcome of a Willaphant order mailbox synchronization.</summary>
/// <param name="NewOrders">The count of new orders imported.</param>
/// <param name="SkippedOrders">The count of orders skipped (already imported).</param>
/// <param name="ReviewQueued">The count of orders queued for manual review (unmatched SKUs).</param>
/// <param name="UnparseableEmails">The count of emails that could not be parsed.</param>
public sealed record WillaphantOrderRefreshResult(
    int NewOrders,
    int SkippedOrders,
    int ReviewQueued,
    int UnparseableEmails);

/// <summary>The current status of Willaphant mailbox synchronization.</summary>
/// <param name="LastSuccessfulSyncUtc">When the last successful sync completed, or <see langword="null"/> if never synced.</param>
/// <param name="LastAttemptUtc">When a sync was last attempted, or <see langword="null"/> if never attempted.</param>
/// <param name="LastErrorMessage">The last error message, or <see langword="null"/> if no error.</param>
/// <param name="ReviewQueueCount">The count of orders awaiting manual review.</param>
/// <param name="UnparseableCount">The count of unparseable emails awaiting retry.</param>
public sealed record WillaphantOrderSyncStatus(
    DateTimeOffset? LastSuccessfulSyncUtc,
    DateTimeOffset? LastAttemptUtc,
    string? LastErrorMessage,
    int ReviewQueueCount,
    int UnparseableCount);

/// <summary>The result of fetching the review queue.</summary>
/// <param name="ReviewItems">Orders awaiting manual SKU resolution.</param>
/// <param name="UnparseableItems">Emails that could not be parsed.</param>
public sealed record WillaphantReviewQueueResult(
    IReadOnlyList<WillaphantReviewItem> ReviewItems,
    IReadOnlyList<UnparseableEmailItem> UnparseableItems);

/// <summary>A single order in the review queue.</summary>
/// <param name="Id">The review item entity ID.</param>
/// <param name="OrderNumber">The Willaphant order number.</param>
/// <param name="OrderDate">The order date, or null if not provided.</param>
/// <param name="ShipDate">The ship-by date, or null if not provided.</param>
/// <param name="RetailerName">The retailer name, or null if not provided.</param>
/// <param name="LineItems">The parsed line items.</param>
/// <param name="FailureReason">Why the order requires manual review.</param>
/// <param name="ReceivedAtUtc">When the email was received.</param>
public sealed record WillaphantReviewItem(
    Guid Id,
    string OrderNumber,
    DateOnly? OrderDate,
    DateOnly? ShipDate,
    string? RetailerName,
    IReadOnlyList<WillaphantReviewLineItem> LineItems,
    string FailureReason,
    DateTimeOffset ReceivedAtUtc);

/// <summary>A line item in a review queue order.</summary>
/// <param name="Position">The 1-indexed position of the line.</param>
/// <param name="Sku">The Willaphant SKU, or null if not provided.</param>
/// <param name="Description">The product description.</param>
/// <param name="Quantity">The order quantity.</param>
/// <param name="UnitPrice">The unit price.</param>
/// <param name="MatchedVariantId">The matched catalog variant ID, or null if unmatched.</param>
/// <param name="MatchStatus">The match status message (e.g., "SKU not found").</param>
public sealed record WillaphantReviewLineItem(
    int Position,
    string? Sku,
    string Description,
    int Quantity,
    decimal UnitPrice,
    Guid? MatchedVariantId,
    string? MatchStatus);

/// <summary>An unparseable email reference.</summary>
/// <param name="Id">The reference entity ID.</param>
/// <param name="MailboxUidValidity">The mailbox UIDVALIDITY.</param>
/// <param name="MessageUid">The message UID.</param>
/// <param name="SubjectLine">The email subject line.</param>
/// <param name="FailureReason">Why the email could not be parsed.</param>
/// <param name="ReceivedAtUtc">When the email was received.</param>
public sealed record UnparseableEmailItem(
    Guid Id,
    long MailboxUidValidity,
    uint MessageUid,
    string SubjectLine,
    string FailureReason,
    DateTimeOffset ReceivedAtUtc);
