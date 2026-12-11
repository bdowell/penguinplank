using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Operations;

/// <summary>The outcome of one line in a bulk advance.</summary>
/// <param name="LineId">The line's identifier.</param>
/// <param name="Row">The queue row the line was advanced from.</param>
/// <param name="Outcome">The result of the advance.</param>
public sealed record LineRunResult(Guid LineId, QueueRow Row, AdvanceOutcome Outcome);

/// <summary>The progress of a bulk advance.</summary>
/// <param name="Completed">The number of lines finished so far.</param>
/// <param name="Total">The number of lines the run will advance.</param>
public sealed record BulkProgress(int Completed, int Total);

/// <summary>The per-line outcomes of a bulk advance, in the order the lines were run.</summary>
/// <param name="Outcomes">One entry per line that was attempted.</param>
public sealed record BulkRunResult(IReadOnlyList<LineRunResult> Outcomes)
{
    /// <summary>Gets the idempotency key trackers of the run, so a retry reuses each line's key.</summary>
    internal IReadOnlyDictionary<Guid, CommandKeyTracker> Trackers { get; init; } = new Dictionary<Guid, CommandKeyTracker>();

    /// <summary>Gets the lines that advanced.</summary>
    public IReadOnlyList<LineRunResult> Succeeded => [.. Outcomes.Where(result => result.Outcome.IsSuccess)];

    /// <summary>Gets the lines that failed in a way that may be retried: a connectivity loss or a rejection.</summary>
    public IReadOnlyList<LineRunResult> Failed =>
        [.. Outcomes.Where(result => result.Outcome.Failure is AdvanceFailure.Connectivity or AdvanceFailure.Rejected)];

    /// <summary>Gets the lines that someone else changed. They are never retried with the old version token.</summary>
    public IReadOnlyList<LineRunResult> Stale => [.. Outcomes.Where(result => result.Outcome.Failure == AdvanceFailure.Stale)];
}
