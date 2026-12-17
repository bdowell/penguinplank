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
