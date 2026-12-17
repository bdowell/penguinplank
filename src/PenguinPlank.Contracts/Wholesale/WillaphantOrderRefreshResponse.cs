namespace PenguinPlank.Contracts.Wholesale;

/// <summary>Response for a Willaphant mailbox sync operation.</summary>
/// <param name="Status">Sync status (Completed, PartialFailure, NoClient).</param>
/// <param name="OrderCount">Total number of messages processed.</param>
/// <param name="NewOrderCount">Number of new orders imported.</param>
/// <param name="FailedCount">Number of messages that failed to process.</param>
public sealed record WillaphantOrderRefreshResponse(
    string Status,
    int OrderCount,
    int NewOrderCount,
    int FailedCount);
