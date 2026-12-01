namespace PenguinPlank.Contracts.Integrations;

/// <summary>The versioned transport shape for one sync run in the Owner's history (requirement R11 / 3.12).</summary>
public sealed record SyncRunResponse
{
    /// <summary>The run identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>The owning integration connection.</summary>
    public required Guid ConnectionId { get; init; }

    /// <summary>The resource the run synchronized.</summary>
    public required string Resource { get; init; }

    /// <summary>The number of items processed.</summary>
    public required int ProcessedCount { get; init; }

    /// <summary>The number of items that failed.</summary>
    public required int FailedCount { get; init; }

    /// <summary>When the run started.</summary>
    public required DateTimeOffset StartedAtUtc { get; init; }

    /// <summary>When the run completed; <see langword="null"/> while it is running.</summary>
    public DateTimeOffset? CompletedAtUtc { get; init; }

    /// <summary>The last successful synchronization the run observed, if any.</summary>
    public DateTimeOffset? LastSuccessAtUtc { get; init; }
}
