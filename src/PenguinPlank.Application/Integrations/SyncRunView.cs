namespace PenguinPlank.Application.Integrations;

/// <summary>One sync run as shown to the Owner (requirement R11 / 3.12).</summary>
/// <param name="Id">The run identifier.</param>
/// <param name="ConnectionId">The owning connection.</param>
/// <param name="Resource">The resource the run synchronized.</param>
/// <param name="ProcessedCount">The number of items processed.</param>
/// <param name="FailedCount">The number of items that failed.</param>
/// <param name="StartedAtUtc">When the run started.</param>
/// <param name="CompletedAtUtc">When the run completed, or <see langword="null"/> while it is running.</param>
/// <param name="LastSuccessAtUtc">The last successful synchronization the run observed, if any.</param>
public sealed record SyncRunView(
    Guid Id,
    Guid ConnectionId,
    string Resource,
    int ProcessedCount,
    int FailedCount,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    DateTimeOffset? LastSuccessAtUtc);
