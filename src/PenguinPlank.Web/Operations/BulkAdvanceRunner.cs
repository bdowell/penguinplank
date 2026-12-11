using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Operations;

/// <summary>
/// Advances a bulk plan one line at a time through <see cref="ILineAdvanceService"/>.
/// </summary>
/// <remarks>
/// Each line has its own <see cref="CommandKeyTracker"/>, so the key is generated once per line and reused on retry
/// while the outcome is unknown. The runner never sends an override reason: overrides belong to the details panel.
/// </remarks>
public sealed class BulkAdvanceRunner
{
    private readonly ILineAdvanceService _advanceService;
    private readonly IIdempotencyKeyGenerator _keyGenerator;

    /// <summary>Initializes a new instance of the <see cref="BulkAdvanceRunner"/> class.</summary>
    /// <param name="advanceService">Advances a single line.</param>
    /// <param name="keyGenerator">Supplies the idempotency key of each line.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public BulkAdvanceRunner(ILineAdvanceService advanceService, IIdempotencyKeyGenerator keyGenerator)
    {
        ArgumentNullException.ThrowIfNull(advanceService);
        ArgumentNullException.ThrowIfNull(keyGenerator);
        _advanceService = advanceService;
        _keyGenerator = keyGenerator;
    }

    /// <summary>Advances every line of a plan, one at a time and in plan order.</summary>
    /// <param name="plan">The plan to run.</param>
    /// <param name="progress">Receives progress before the first line and after each line, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token that stops the run.</param>
    /// <returns>The outcomes of the lines attempted. A failed line never stops the run.</returns>
    /// <remarks>
    /// Cancellation is checked before each line. The runner then stops and returns the outcomes gathered so far
    /// instead of throwing, because a half-finished bulk advance has already changed data and the caller needs
    /// those outcomes to reload the queue. A cancelled in-flight call is not recorded.
    /// </remarks>
    public Task<BulkRunResult> RunAsync(BulkAdvancePlan plan, IProgress<BulkProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var trackers = new Dictionary<Guid, CommandKeyTracker>();
        foreach (QueueRow row in plan.Advance)
        {
            trackers[row.Line.LineId] = new CommandKeyTracker(_keyGenerator);
        }

        return RunLinesAsync(plan.Advance, trackers, [], progress, cancellationToken);
    }

    /// <summary>Retries the lines of a previous run that may still be retried.</summary>
    /// <param name="previous">The earlier result.</param>
    /// <param name="progress">Receives progress before the first line and after each line, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token that stops the run.</param>
    /// <returns>
    /// The earlier outcomes with each retried line's outcome replaced by its new outcome. Succeeded and stale lines
    /// are carried over unchanged and never called again.
    /// </returns>
    /// <remarks>
    /// A line is retried only when it failed with <see cref="AdvanceFailure.Connectivity"/>, or with
    /// <see cref="AdvanceFailure.Rejected"/> while its tracker still holds the original key. The tracker keeps the
    /// key only when the outcome is unknown (a server error, rate limit or unexpected failure, all of which map to
    /// Rejected here). A definite rejection releases the key, so a retry would need a new key and send the same
    /// command again as a new one. Such a line stays listed as failed and is not retried automatically.
    /// </remarks>
    public Task<BulkRunResult> RetryFailedAsync(BulkRunResult previous, IProgress<BulkProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(previous);
        List<LineRunResult> retryable = [.. previous.Failed.Where(result => IsRetryable(result, previous.Trackers))];
        Dictionary<Guid, CommandKeyTracker> trackers = new(previous.Trackers);
        foreach (LineRunResult result in retryable)
        {
            trackers.TryAdd(result.LineId, new CommandKeyTracker(_keyGenerator));
        }

        return RunLinesAsync([.. retryable.Select(result => result.Row)], trackers, previous.Outcomes, progress, cancellationToken);
    }

    private static bool IsRetryable(LineRunResult result, IReadOnlyDictionary<Guid, CommandKeyTracker> trackers) =>
        result.Outcome.Failure switch
        {
            AdvanceFailure.Connectivity => true,
            AdvanceFailure.Rejected => trackers.TryGetValue(result.LineId, out CommandKeyTracker? tracker) && tracker.PendingKey is not null,
            _ => false,
        };

    private static string SignatureOf(BoardLine line) => $"{line.LineId}:{line.NextStageId}:{line.ETag}";

    private async Task<BulkRunResult> RunLinesAsync(
        IReadOnlyList<QueueRow> rows,
        Dictionary<Guid, CommandKeyTracker> trackers,
        IReadOnlyList<LineRunResult> existing,
        IProgress<BulkProgress>? progress,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, LineRunResult> fresh = [];
        progress?.Report(new BulkProgress(0, rows.Count));
        int completed = 0;
        foreach (QueueRow row in rows)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            BoardLine line = row.Line;
            CommandKeyTracker tracker = trackers[line.LineId];
            var request = new AdvanceRequest(line, tracker.KeyFor(SignatureOf(line)), null);
            AdvanceOutcome outcome;
            try
            {
                outcome = await _advanceService.AdvanceAsync(request, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            // A connectivity failure without an error body is still an unknown outcome, so the key is kept.
            if (outcome.IsSuccess || outcome.Error is not null || outcome.Failure != AdvanceFailure.Connectivity)
            {
                tracker.Record(outcome.Error);
            }

            fresh[line.LineId] = new LineRunResult(line.LineId, row, outcome);
            completed++;
            progress?.Report(new BulkProgress(completed, rows.Count));
        }

        List<LineRunResult> combined = [];
        foreach (LineRunResult result in existing)
        {
            combined.Add(fresh.Remove(result.LineId, out LineRunResult? replacement) ? replacement : result);
        }

        combined.AddRange(fresh.Values);
        return new BulkRunResult(combined) { Trackers = trackers };
    }
}
