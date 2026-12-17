namespace PenguinPlank.Contracts.Wholesale;

/// <summary>Response for Willaphant mailbox synchronization status.</summary>
/// <param name="LastSuccessfulSyncUtc">When the last successful sync completed, or null if never synced.</param>
/// <param name="LastAttemptUtc">When a sync was last attempted, or null if never attempted.</param>
/// <param name="LastErrorMessage">The last error message, or null if no error.</param>
/// <param name="ReviewQueueCount">The count of orders awaiting manual review.</param>
/// <param name="UnparseableCount">The count of unparseable emails awaiting retry.</param>
public sealed record WillaphantSyncStatusResponse(
    DateTimeOffset? LastSuccessfulSyncUtc,
    DateTimeOffset? LastAttemptUtc,
    string? LastErrorMessage,
    int ReviewQueueCount,
    int UnparseableCount);

