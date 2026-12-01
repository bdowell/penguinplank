namespace PenguinPlank.Application.Integrations.Worker;

/// <summary>
/// The use case for one Background_Worker cycle: lease ready items, hand each to the dispatcher,
/// and record the outcome (requirement 3.15).
/// </summary>
/// <remarks>
/// <para>
/// The caller must establish the system actor (<c>ActorContext.SystemWorker()</c>) for the scope
/// before calling, so the audit interceptor attributes every lease and outcome write to the worker
/// (requirement A7 9.6).
/// </para>
/// <para>
/// A dispatcher exception other than cancellation, or a dispatch that outlasts
/// <see cref="WorkerOptions.EffectiveDispatchTimeout"/>, is a transient failure of that one item
/// and does not stop the cycle. The cause is redacted, logged and stored on the item. Before each
/// item the lease is renewed to a full <see cref="WorkerOptions.LeaseDuration"/>, so an item late in
/// a batch is not reclaimed while it runs. A write that finds the lease lost is counted as lost,
/// not as a success.
/// </para>
/// <para>
/// An item with no attempts left is marked abandoned and reported to the Owner's exception queue.
/// Each cycle first abandons and reports items that crashed on their final attempt, which the
/// lease query would never pick up again.
/// </para>
/// </remarks>
public sealed class WorkItemProcessor
{
    private const string DefaultFailureCause = "The connector reported a transient failure.";
    private const string StuckItemCause = "The lease expired on the final attempt before an outcome was recorded.";

    private readonly IWorkLeaseStore _leaseStore;
    private readonly IWorkItemDispatcher _dispatcher;
    private readonly IRetryScheduler _retryScheduler;
    private readonly IAbandonedWorkReporter _abandonedReporter;
    private readonly IWorkerEventLog _eventLog;
    private readonly TimeProvider _timeProvider;
    private readonly WorkerOptions _options;

    /// <summary>Creates the processor.</summary>
    /// <param name="leaseStore">The lease persistence boundary.</param>
    /// <param name="dispatcher">The connector boundary.</param>
    /// <param name="retryScheduler">The retry decision boundary.</param>
    /// <param name="abandonedReporter">The boundary that queues an exception for an abandoned item.</param>
    /// <param name="eventLog">The structured-event boundary.</param>
    /// <param name="timeProvider">The time source.</param>
    /// <param name="options">The worker settings; validated here.</param>
    public WorkItemProcessor(
        IWorkLeaseStore leaseStore,
        IWorkItemDispatcher dispatcher,
        IRetryScheduler retryScheduler,
        IAbandonedWorkReporter abandonedReporter,
        IWorkerEventLog eventLog,
        TimeProvider timeProvider,
        WorkerOptions options)
    {
        ArgumentNullException.ThrowIfNull(leaseStore);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(retryScheduler);
        ArgumentNullException.ThrowIfNull(abandonedReporter);
        ArgumentNullException.ThrowIfNull(eventLog);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        _leaseStore = leaseStore;
        _dispatcher = dispatcher;
        _retryScheduler = retryScheduler;
        _abandonedReporter = abandonedReporter;
        _eventLog = eventLog;
        _timeProvider = timeProvider;
        _options = options;
    }

    /// <summary>Runs one processing cycle.</summary>
    /// <param name="leaseOwner">The worker instance identifier recorded on each lease.</param>
    /// <param name="cancellationToken">A token to cancel the cycle.</param>
    /// <returns>The counts for the cycle.</returns>
    public async Task<WorkBatchResult> ProcessBatchAsync(string leaseOwner, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseOwner);

        int abandoned = await AbandonStuckItemsAsync(cancellationToken).ConfigureAwait(false);

        DateTimeOffset now = _timeProvider.GetUtcNow();

        IReadOnlyList<LeasedWorkItem> items = await _leaseStore
            .LeaseNextAsync(
                leaseOwner,
                now,
                now + _options.LeaseDuration,
                _options.BatchSize,
                _retryScheduler.MaxTotalAttempts,
                cancellationToken)
            .ConfigureAwait(false);

        int succeeded = 0;
        int rescheduled = 0;
        int released = 0;
        int lost = 0;

        foreach (LeasedWorkItem item in items)
        {
            DateTimeOffset startedAt = _timeProvider.GetUtcNow();
            bool renewed = await _leaseStore
                .ExtendLeaseAsync(item, leaseOwner, startedAt + _options.LeaseDuration, startedAt, cancellationToken)
                .ConfigureAwait(false);

            if (!renewed)
            {
                _eventLog.LeaseLost(item, "renewal");
                lost++;
                continue;
            }

            DispatchResult result = await DispatchAsync(item, cancellationToken).ConfigureAwait(false);
            DateTimeOffset completedAt = _timeProvider.GetUtcNow();
            ItemResolution resolution = await RecordOutcomeAsync(item, leaseOwner, result, completedAt, cancellationToken)
                .ConfigureAwait(false);

            switch (resolution)
            {
                case ItemResolution.Succeeded:
                    succeeded++;
                    break;
                case ItemResolution.Released:
                    released++;
                    break;
                case ItemResolution.Rescheduled:
                    rescheduled++;
                    break;
                case ItemResolution.Abandoned:
                    abandoned++;
                    break;
                default:
                    lost++;
                    break;
            }
        }

        return new WorkBatchResult(items.Count, succeeded, rescheduled, released, lost, abandoned);
    }

    private async Task<int> AbandonStuckItemsAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        IReadOnlyList<LeasedWorkItem> stuck = await _leaseStore
            .FindExpiredExhaustedAsync(now, _retryScheduler.MaxTotalAttempts, _options.BatchSize, cancellationToken)
            .ConfigureAwait(false);

        int abandoned = 0;

        foreach (LeasedWorkItem item in stuck)
        {
            // Report first: if queueing fails the item stays stuck and the next cycle tries again.
            await _abandonedReporter.ReportAsync(item, StuckItemCause, now, cancellationToken).ConfigureAwait(false);

            if (await _leaseStore.AbandonExpiredAsync(item, now, StuckItemCause, cancellationToken).ConfigureAwait(false))
            {
                _eventLog.ItemAbandoned(item, StuckItemCause);
                abandoned++;
            }
        }

        return abandoned;
    }

    private async Task<ItemResolution> RecordOutcomeAsync(
        LeasedWorkItem item,
        string leaseOwner,
        DispatchResult result,
        DateTimeOffset completedAt,
        CancellationToken cancellationToken)
    {
        switch (result.Outcome)
        {
            case DispatchOutcome.Succeeded:
                return await ResolveAsync(
                    item,
                    "completion",
                    ItemResolution.Succeeded,
                    _leaseStore.CompleteAsync(item, leaseOwner, completedAt, cancellationToken)).ConfigureAwait(false);

            case DispatchOutcome.ConnectorDisabled:
                return await ResolveAsync(
                    item,
                    "release",
                    ItemResolution.Released,
                    _leaseStore.ReleaseAsync(item, leaseOwner, completedAt, cancellationToken)).ConfigureAwait(false);

            default:
                return await RecordFailureAsync(item, leaseOwner, result.Cause ?? DefaultFailureCause, completedAt, cancellationToken)
                    .ConfigureAwait(false);
        }
    }

    private async Task<ItemResolution> RecordFailureAsync(
        LeasedWorkItem item,
        string leaseOwner,
        string redactedCause,
        DateTimeOffset completedAt,
        CancellationToken cancellationToken)
    {
        TimeSpan? delay = _retryScheduler.NextDelay(item.AttemptNumber);

        if (delay is not null)
        {
            return await ResolveAsync(
                item,
                "reschedule",
                ItemResolution.Rescheduled,
                _leaseStore.RescheduleAsync(item, leaseOwner, completedAt + delay.Value, completedAt, redactedCause, cancellationToken))
                .ConfigureAwait(false);
        }

        // Report first: if queueing fails the lease expires and the stuck-item pass reports it again.
        await _abandonedReporter.ReportAsync(item, redactedCause, completedAt, cancellationToken).ConfigureAwait(false);

        ItemResolution resolution = await ResolveAsync(
            item,
            "abandon",
            ItemResolution.Abandoned,
            _leaseStore.AbandonAsync(item, leaseOwner, completedAt, redactedCause, cancellationToken)).ConfigureAwait(false);

        if (resolution == ItemResolution.Abandoned)
        {
            _eventLog.ItemAbandoned(item, redactedCause);
        }

        return resolution;
    }

    private async Task<ItemResolution> ResolveAsync(
        LeasedWorkItem item,
        string stage,
        ItemResolution onHeld,
        Task<bool> write)
    {
        if (await write.ConfigureAwait(false))
        {
            return onHeld;
        }

        _eventLog.LeaseLost(item, stage);
        return ItemResolution.Lost;
    }

    private async Task<DispatchResult> DispatchAsync(LeasedWorkItem item, CancellationToken cancellationToken)
    {
        TimeSpan timeout = _options.EffectiveDispatchTimeout;
        using CancellationTokenSource dispatchCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<DispatchOutcome>? dispatch = null;

        try
        {
            dispatch = _dispatcher.DispatchAsync(item, dispatchCancellation.Token);
            DispatchOutcome outcome = await dispatch.WaitAsync(timeout, _timeProvider, cancellationToken).ConfigureAwait(false);
            return new DispatchResult(outcome, null);
        }
        catch (TimeoutException) when (dispatch is { IsCompleted: false })
        {
            // Ask the connector to stop and keep any later fault of the abandoned task observed.
            await dispatchCancellation.CancelAsync().ConfigureAwait(false);
            _ = dispatch.ContinueWith(
                static task =>
                {
                    _ = task.Exception;
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            _eventLog.DispatchTimedOut(item, timeout);
            return new DispatchResult(
                DispatchOutcome.TransientFailure,
                SyncErrorRedactor.Redact($"Dispatch timed out after {timeout.TotalSeconds:0.###} seconds."));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A connector fault is handled as a transient failure of this item only.
            string cause = SyncErrorRedactor.Redact($"{exception.GetType().Name}: {exception.Message}");
            _eventLog.DispatchFailed(item, exception.GetType().Name, cause);
            return new DispatchResult(DispatchOutcome.TransientFailure, cause);
        }
    }

    private readonly record struct DispatchResult(DispatchOutcome Outcome, string? Cause);

    private enum ItemResolution
    {
        Succeeded,
        Released,
        Rescheduled,
        Abandoned,
        Lost,
    }
}
