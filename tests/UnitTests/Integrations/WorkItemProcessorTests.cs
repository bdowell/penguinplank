using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.Integrations.Worker;

namespace UnitTests.Integrations;

/// <summary>
/// Use-case tests for one Background_Worker cycle (requirement 3.15). Time comes from a
/// <see cref="FakeTimeProvider"/>; the lease store, dispatcher and retry scheduler are hand-written
/// fakes.
/// </summary>
public class WorkItemProcessorTests
{
    private const string Owner = "worker-1";

    private static readonly DateTimeOffset s_start = new(2025, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly WorkerOptions s_options = new(
        PollInterval: TimeSpan.FromSeconds(30),
        LeaseDuration: TimeSpan.FromMinutes(5),
        BatchSize: 7,
        DispatchTimeout: TimeSpan.FromMinutes(2));

    [Fact]
    public async Task ProcessBatchAsync_AnyBatch_LeasesWithNowLeaseExpiryBatchSizeAndAttemptLimitAsync()
    {
        var clock = new FakeTimeProvider(s_start);
        var store = new RecordingWorkLeaseStore([]);
        WorkItemProcessor processor = CreateProcessor(store, _ => DispatchOutcome.Succeeded, clock, maxTotalAttempts: 4);

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        LeaseCall call = Assert.Single(store.Leases);
        Assert.Equal(Owner, call.LeaseOwner);
        Assert.Equal(s_start, call.NowUtc);
        Assert.Equal(s_start + s_options.LeaseDuration, call.LeaseExpiresAtUtc);
        Assert.Equal(s_options.BatchSize, call.BatchSize);
        Assert.Equal(4, call.MaxTotalAttempts);
        Assert.Equal(new WorkBatchResult(0, 0, 0, 0), result);
    }

    [Fact]
    public async Task ProcessBatchAsync_LaterCycle_LeasesFromTheAdvancedClockAsync()
    {
        var clock = new FakeTimeProvider(s_start);
        var store = new RecordingWorkLeaseStore([]);
        WorkItemProcessor processor = CreateProcessor(store, _ => DispatchOutcome.Succeeded, clock);

        await processor.ProcessBatchAsync(Owner, CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(10));
        await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        Assert.Equal(s_start, store.Leases[0].NowUtc);
        Assert.Equal(s_start.AddMinutes(10), store.Leases[1].NowUtc);
        Assert.Equal(s_start.AddMinutes(15), store.Leases[1].LeaseExpiresAtUtc);
    }

    [Fact]
    public async Task ProcessBatchAsync_SucceededItem_CompletesWithCompletionInstantAsync()
    {
        var clock = new FakeTimeProvider(s_start);
        LeasedWorkItem item = Item(WorkItemKind.Inbox, attemptNumber: 1);
        var store = new RecordingWorkLeaseStore([item]);
        var dispatcher = new ScriptedDispatcher(_ =>
        {
            clock.Advance(TimeSpan.FromSeconds(3));
            return DispatchOutcome.Succeeded;
        });
        WorkItemProcessor processor = Build(store, dispatcher, clock);

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        OutcomeCall outcome = Assert.Single(store.Outcomes);
        Assert.Equal(nameof(IWorkLeaseStore.CompleteAsync), outcome.Method);
        Assert.Equal(item, outcome.Item);
        Assert.Equal(Owner, outcome.LeaseOwner);
        Assert.Equal(s_start.AddSeconds(3), outcome.NowUtc);
        Assert.Equal(new WorkBatchResult(1, 1, 0, 0), result);
    }

    [Fact]
    public async Task ProcessBatchAsync_TransientFailure_ReschedulesAfterBackoffDelayAsync()
    {
        var clock = new FakeTimeProvider(s_start);
        LeasedWorkItem item = Item(WorkItemKind.Outbox, attemptNumber: 2);
        var store = new RecordingWorkLeaseStore([item]);
        WorkItemProcessor processor = CreateProcessor(store, _ => DispatchOutcome.TransientFailure, clock, maxTotalAttempts: 5);

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        OutcomeCall outcome = Assert.Single(store.Outcomes);
        Assert.Equal(nameof(IWorkLeaseStore.RescheduleAsync), outcome.Method);
        Assert.Equal(s_start + TimeSpan.FromMinutes(1), outcome.RetryAtUtc);
        Assert.Equal(new WorkBatchResult(1, 0, 1, 0), result);
    }

    [Fact]
    public async Task ProcessBatchAsync_ConnectorDisabled_ReleasesWithoutCountingAnAttemptAsync()
    {
        LeasedWorkItem item = Item(WorkItemKind.Outbox, attemptNumber: 1);
        var store = new RecordingWorkLeaseStore([item]);
        WorkItemProcessor processor = CreateProcessor(store, _ => DispatchOutcome.ConnectorDisabled, new FakeTimeProvider(s_start));

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        Assert.Equal(nameof(IWorkLeaseStore.ReleaseAsync), Assert.Single(store.Outcomes).Method);
        Assert.Equal(new WorkBatchResult(1, 0, 0, 1), result);
    }

    [Fact]
    public async Task ProcessBatchAsync_DispatcherThrows_ReschedulesThatItemAndContinuesAsync()
    {
        LeasedWorkItem faulty = Item(WorkItemKind.Inbox, attemptNumber: 1);
        LeasedWorkItem healthy = Item(WorkItemKind.Outbox, attemptNumber: 1);
        var store = new RecordingWorkLeaseStore([faulty, healthy]);
        var dispatcher = new ScriptedDispatcher(item => item.Id == faulty.Id
            ? throw new InvalidOperationException("connector fault")
            : DispatchOutcome.Succeeded);
        WorkItemProcessor processor = Build(store, dispatcher, new FakeTimeProvider(s_start));

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        Assert.Equal(
            [nameof(IWorkLeaseStore.RescheduleAsync), nameof(IWorkLeaseStore.CompleteAsync)],
            store.Outcomes.Select(outcome => outcome.Method));
        Assert.Equal(new WorkBatchResult(2, 1, 1, 0), result);
    }

    [Fact]
    public async Task ProcessBatchAsync_MixedBatch_CountsEachOutcomeAsync()
    {
        LeasedWorkItem ok = Item(WorkItemKind.Inbox, 1);
        LeasedWorkItem failed = Item(WorkItemKind.Inbox, 1);
        LeasedWorkItem disabled = Item(WorkItemKind.Outbox, 1);
        var store = new RecordingWorkLeaseStore([ok, failed, disabled]);
        WorkItemProcessor processor = CreateProcessor(
            store,
            item => item.Id == ok.Id ? DispatchOutcome.Succeeded
                : item.Id == failed.Id ? DispatchOutcome.TransientFailure
                : DispatchOutcome.ConnectorDisabled,
            new FakeTimeProvider(s_start));

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        Assert.Equal(new WorkBatchResult(3, 1, 1, 1), result);
    }

    [Fact]
    public async Task ProcessBatchAsync_CancelledToken_PropagatesCancellationAsync()
    {
        var store = new RecordingWorkLeaseStore([]);
        WorkItemProcessor processor = CreateProcessor(store, _ => DispatchOutcome.Succeeded, new FakeTimeProvider(s_start));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => processor.ProcessBatchAsync(Owner, cancellation.Token));
    }

    [Fact]
    public async Task ProcessBatchAsync_DispatcherCancelled_DoesNotTreatItAsTransientFailureAsync()
    {
        LeasedWorkItem item = Item(WorkItemKind.Inbox, 1);
        var store = new RecordingWorkLeaseStore([item]);
        var dispatcher = new ScriptedDispatcher(_ => throw new OperationCanceledException());
        WorkItemProcessor processor = Build(store, dispatcher, new FakeTimeProvider(s_start));

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => processor.ProcessBatchAsync(Owner, CancellationToken.None));

        Assert.Empty(store.Outcomes);
    }

    [Fact]
    public async Task ProcessBatchAsync_AttemptsExhausted_ReportsThenAbandonsInsteadOfReschedulingAsync()
    {
        var clock = new FakeTimeProvider(s_start);
        LeasedWorkItem item = Item(WorkItemKind.Inbox, attemptNumber: 3);
        var store = new RecordingWorkLeaseStore([item]);
        var reporter = new RecordingAbandonedWorkReporter(store.CallOrder);
        var log = new RecordingWorkerEventLog();
        WorkItemProcessor processor = Build(
            store, new ScriptedDispatcher(_ => DispatchOutcome.TransientFailure), clock, reporter, log, maxTotalAttempts: 3);

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        OutcomeCall outcome = Assert.Single(store.Outcomes);
        Assert.Equal(nameof(IWorkLeaseStore.AbandonAsync), outcome.Method);
        (LeasedWorkItem Item, string Cause, DateTimeOffset NowUtc) report = Assert.Single(reporter.Reports);
        Assert.Equal(item, report.Item);
        Assert.Equal(outcome.Cause, report.Cause);
        Assert.Equal(
            [nameof(IWorkLeaseStore.ExtendLeaseAsync), "Report", nameof(IWorkLeaseStore.AbandonAsync)],
            store.CallOrder);
        Assert.Contains("ItemAbandoned", log.Events);
        Assert.Equal(new WorkBatchResult(1, 0, 0, 0, Lost: 0, Abandoned: 1), result);
    }

    [Fact]
    public async Task ProcessBatchAsync_AttemptsExhaustedButLeaseLost_CountsLostAndDoesNotLogAbandonedAsync()
    {
        LeasedWorkItem item = Item(WorkItemKind.Outbox, attemptNumber: 3);
        var store = new RecordingWorkLeaseStore([item]);
        store.LostMethods.Add(nameof(IWorkLeaseStore.AbandonAsync));
        var log = new RecordingWorkerEventLog();
        WorkItemProcessor processor = Build(
            store, new ScriptedDispatcher(_ => DispatchOutcome.TransientFailure), new FakeTimeProvider(s_start), eventLog: log);

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        Assert.Equal(new WorkBatchResult(1, 0, 0, 0, Lost: 1, Abandoned: 0), result);
        Assert.Equal(["LeaseLost:abandon"], log.Events);
    }

    [Fact]
    public async Task ProcessBatchAsync_ReportFails_PropagatesAndLeavesTheItemUnabandonedAsync()
    {
        LeasedWorkItem item = Item(WorkItemKind.Inbox, attemptNumber: 3);
        var store = new RecordingWorkLeaseStore([item]);
        var reporter = new ThrowingReporter();
        WorkItemProcessor processor = Build(
            store, new ScriptedDispatcher(_ => DispatchOutcome.TransientFailure), new FakeTimeProvider(s_start), reporter);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => processor.ProcessBatchAsync(Owner, CancellationToken.None));

        Assert.Empty(store.Outcomes);
    }

    [Fact]
    public async Task ProcessBatchAsync_StuckItemsFromCrashedFinalAttempt_AreReportedAndAbandonedBeforeLeasingAsync()
    {
        var clock = new FakeTimeProvider(s_start);
        LeasedWorkItem stuck = Item(WorkItemKind.Outbox, attemptNumber: 3);
        var store = new RecordingWorkLeaseStore([]);
        store.StuckItems.Add(stuck);
        var reporter = new RecordingAbandonedWorkReporter(store.CallOrder);
        var log = new RecordingWorkerEventLog();
        WorkItemProcessor processor = Build(
            store, new ScriptedDispatcher(_ => DispatchOutcome.Succeeded), clock, reporter, log);

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        Assert.Equal(stuck, Assert.Single(reporter.Reports).Item);
        OutcomeCall abandon = Assert.Single(store.ExpiredAbandons);
        Assert.Equal(stuck, abandon.Item);
        Assert.Equal(s_start, abandon.NowUtc);
        Assert.False(string.IsNullOrWhiteSpace(abandon.Cause));
        Assert.Equal(["Report", nameof(IWorkLeaseStore.AbandonExpiredAsync)], store.CallOrder);
        Assert.Contains("ItemAbandoned", log.Events);
        Assert.Equal(new WorkBatchResult(0, 0, 0, 0, Lost: 0, Abandoned: 1), result);
    }

    [Fact]
    public async Task ProcessBatchAsync_DispatcherThrows_LogsRedactedCauseAndStoresItOnTheItemAsync()
    {
        LeasedWorkItem item = Item(WorkItemKind.Outbox, attemptNumber: 1);
        var store = new RecordingWorkLeaseStore([item]);
        var log = new RecordingWorkerEventLog();
        var dispatcher = new ScriptedDispatcher(_ =>
            throw new InvalidOperationException("rejected: password=hunter2 for owner@example.com"));
        WorkItemProcessor processor = Build(store, dispatcher, new FakeTimeProvider(s_start), eventLog: log);

        await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        OutcomeCall outcome = Assert.Single(store.Outcomes);
        Assert.Equal(nameof(IWorkLeaseStore.RescheduleAsync), outcome.Method);
        Assert.NotNull(outcome.Cause);
        Assert.Contains(nameof(InvalidOperationException), outcome.Cause);
        Assert.DoesNotContain("hunter2", outcome.Cause);
        Assert.DoesNotContain("owner@example.com", outcome.Cause);
        (LeasedWorkItem Item, string ExceptionType, string Cause) failure = Assert.Single(log.DispatchFailures);
        Assert.Equal(item, failure.Item);
        Assert.Equal(nameof(InvalidOperationException), failure.ExceptionType);
        Assert.Equal(outcome.Cause, failure.Cause);
    }

    [Fact]
    public async Task ProcessBatchAsync_DispatchOutlastsTimeout_CancelsItAndReschedulesWithTimeoutCauseAsync()
    {
        var clock = new TimerObservingTimeProvider(s_start);
        LeasedWorkItem item = Item(WorkItemKind.Outbox, attemptNumber: 1);
        var store = new RecordingWorkLeaseStore([item]);
        var log = new RecordingWorkerEventLog();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<DispatchOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken seen = default;
        var dispatcher = new AsyncScriptedDispatcher((_, token) =>
        {
            seen = token;
            started.SetResult();
            return never.Task;
        });
        WorkItemProcessor processor = Build(store, dispatcher, clock, eventLog: log);

        Task<WorkBatchResult> run = processor.ProcessBatchAsync(Owner, CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await clock.TimerCreated.WaitAsync(TimeSpan.FromSeconds(10));
        clock.Advance(s_options.EffectiveDispatchTimeout);

        WorkBatchResult result = await run.WaitAsync(TimeSpan.FromSeconds(10));

        OutcomeCall outcome = Assert.Single(store.Outcomes);
        Assert.Equal(nameof(IWorkLeaseStore.RescheduleAsync), outcome.Method);
        Assert.Contains("timed out", outcome.Cause);
        Assert.True(seen.IsCancellationRequested);
        Assert.Equal(["DispatchTimedOut"], log.Events);
        Assert.Equal(new WorkBatchResult(1, 0, 1, 0), result);
    }

    [Fact]
    public async Task ProcessBatchAsync_StoppingTokenCancelledDuringDispatch_PropagatesWithoutRecordingAsync()
    {
        LeasedWorkItem item = Item(WorkItemKind.Inbox, attemptNumber: 1);
        var store = new RecordingWorkLeaseStore([item]);
        var log = new RecordingWorkerEventLog();
        using var stopping = new CancellationTokenSource();
        var dispatcher = new AsyncScriptedDispatcher(async (_, token) =>
        {
            await stopping.CancelAsync();
            await Task.Delay(Timeout.Infinite, token);
            return DispatchOutcome.Succeeded;
        });
        WorkItemProcessor processor = Build(store, dispatcher, new FakeTimeProvider(s_start), eventLog: log);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processor.ProcessBatchAsync(Owner, stopping.Token));

        Assert.Empty(store.Outcomes);
        Assert.Empty(log.Events);
    }

    [Fact]
    public async Task ProcessBatchAsync_EachItem_RenewsItsLeaseFromTheCurrentInstantAsync()
    {
        var clock = new FakeTimeProvider(s_start);
        LeasedWorkItem first = Item(WorkItemKind.Inbox, 1);
        LeasedWorkItem second = Item(WorkItemKind.Outbox, 1);
        var store = new RecordingWorkLeaseStore([first, second]);
        var dispatcher = new ScriptedDispatcher(_ =>
        {
            clock.Advance(TimeSpan.FromMinutes(1));
            return DispatchOutcome.Succeeded;
        });
        WorkItemProcessor processor = Build(store, dispatcher, clock);

        await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        Assert.Equal(
            [(first, s_start + s_options.LeaseDuration, s_start), (second, s_start.AddMinutes(6), s_start.AddMinutes(1))],
            store.Extensions);
    }

    [Fact]
    public async Task ProcessBatchAsync_LeaseLostBeforeDispatch_SkipsTheItemAndCountsItLostAsync()
    {
        LeasedWorkItem lost = Item(WorkItemKind.Inbox, 2);
        LeasedWorkItem next = Item(WorkItemKind.Outbox, 1);
        var store = new RecordingWorkLeaseStore([lost, next]);
        store.LostMethods.Add(nameof(IWorkLeaseStore.ExtendLeaseAsync));
        var dispatcher = new ScriptedDispatcher(_ => DispatchOutcome.Succeeded);
        var log = new RecordingWorkerEventLog();
        WorkItemProcessor processor = Build(store, dispatcher, new FakeTimeProvider(s_start), eventLog: log);

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        Assert.Empty(dispatcher.Dispatched);
        Assert.Empty(store.Outcomes);
        Assert.Equal(["LeaseLost:renewal", "LeaseLost:renewal"], log.Events);
        Assert.Equal(new WorkBatchResult(2, 0, 0, 0, Lost: 2), result);
    }

    [Fact]
    public async Task ProcessBatchAsync_CompletionReportsLeaseLost_CountsLostNotSucceededAndLogsAsync()
    {
        LeasedWorkItem item = Item(WorkItemKind.Outbox, 1);
        var store = new RecordingWorkLeaseStore([item]);
        store.LostMethods.Add(nameof(IWorkLeaseStore.CompleteAsync));
        var log = new RecordingWorkerEventLog();
        WorkItemProcessor processor = Build(
            store, new ScriptedDispatcher(_ => DispatchOutcome.Succeeded), new FakeTimeProvider(s_start), eventLog: log);

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        Assert.Equal(new WorkBatchResult(1, 0, 0, 0, Lost: 1), result);
        Assert.Equal(["LeaseLost:completion"], log.Events);
    }

    [Theory]
    [InlineData(nameof(IWorkLeaseStore.RescheduleAsync), DispatchOutcome.TransientFailure, "LeaseLost:reschedule")]
    [InlineData(nameof(IWorkLeaseStore.ReleaseAsync), DispatchOutcome.ConnectorDisabled, "LeaseLost:release")]
    public async Task ProcessBatchAsync_OutcomeWriteReportsLeaseLost_CountsLostAsync(
        string lostMethod, DispatchOutcome outcome, string expectedEvent)
    {
        var store = new RecordingWorkLeaseStore([Item(WorkItemKind.Inbox, 1)]);
        store.LostMethods.Add(lostMethod);
        var log = new RecordingWorkerEventLog();
        WorkItemProcessor processor = Build(
            store, new ScriptedDispatcher(_ => outcome), new FakeTimeProvider(s_start), eventLog: log);

        WorkBatchResult result = await processor.ProcessBatchAsync(Owner, CancellationToken.None);

        Assert.Equal(new WorkBatchResult(1, 0, 0, 0, Lost: 1), result);
        Assert.Equal([expectedEvent], log.Events);
    }

    [Fact]
    public void Validate_DispatchTimeoutLongerThanHalfTheLease_Throws()
    {
        WorkerOptions invalid = s_options with { DispatchTimeout = TimeSpan.FromMinutes(3) };

        Assert.Throws<ArgumentOutOfRangeException>(invalid.Validate);
    }

    [Fact]
    public void Validate_NonPositiveDispatchTimeout_Throws()
    {
        WorkerOptions invalid = s_options with { DispatchTimeout = TimeSpan.Zero };

        Assert.Throws<ArgumentOutOfRangeException>(invalid.Validate);
    }

    [Fact]
    public void EffectiveDispatchTimeout_NotConfigured_IsHalfTheLease()
    {
        WorkerOptions options = s_options with { DispatchTimeout = null };

        Assert.Equal(TimeSpan.FromMinutes(2.5), options.EffectiveDispatchTimeout);
        options.Validate();
    }
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ProcessBatchAsync_BlankLeaseOwner_ThrowsAsync(string owner)
    {
        WorkItemProcessor processor = CreateProcessor(
            new RecordingWorkLeaseStore([]), _ => DispatchOutcome.Succeeded, new FakeTimeProvider(s_start));

        await Assert.ThrowsAsync<ArgumentException>(() => processor.ProcessBatchAsync(owner, CancellationToken.None));
    }

    [Fact]
    public void Constructor_NonPositiveLeaseDuration_Throws()
    {
        WorkerOptions invalid = s_options with { LeaseDuration = TimeSpan.Zero };

        Assert.Throws<ArgumentOutOfRangeException>(() => Build(
            new RecordingWorkLeaseStore([]),
            new ScriptedDispatcher(_ => DispatchOutcome.Succeeded),
            new FakeTimeProvider(s_start),
            options: invalid));
    }

    private static LeasedWorkItem Item(WorkItemKind kind, int attemptNumber)
    {
        return new LeasedWorkItem(kind, Guid.NewGuid(), Guid.NewGuid(), "payload-1", attemptNumber);
    }

    private static WorkItemProcessor CreateProcessor(
        RecordingWorkLeaseStore store,
        Func<LeasedWorkItem, DispatchOutcome> script,
        FakeTimeProvider clock,
        int maxTotalAttempts = 3)
    {
        return Build(store, new ScriptedDispatcher(script), clock, maxTotalAttempts: maxTotalAttempts);
    }

    private static WorkItemProcessor Build(
        IWorkLeaseStore store,
        IWorkItemDispatcher dispatcher,
        FakeTimeProvider clock,
        IAbandonedWorkReporter? reporter = null,
        IWorkerEventLog? eventLog = null,
        int maxTotalAttempts = 3,
        WorkerOptions? options = null)
    {
        return new WorkItemProcessor(
            store,
            dispatcher,
            new FixedRetryScheduler(maxTotalAttempts, TimeSpan.FromMinutes(1)),
            reporter ?? new RecordingAbandonedWorkReporter(),
            eventLog ?? new RecordingWorkerEventLog(),
            clock,
            options ?? s_options);
    }

    /// <summary>A fake clock that reports when the code under test has created a timer, so a test advances time only once the timeout it exercises is registered.</summary>
    private sealed class TimerObservingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private readonly TaskCompletionSource _timerCreated = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task TimerCreated => _timerCreated.Task;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            _timerCreated.TrySetResult();
            return timer;
        }
    }

    private sealed class ThrowingReporter : IAbandonedWorkReporter
    {
        public Task ReportAsync(
            LeasedWorkItem item, string redactedCause, DateTimeOffset nowUtc, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("queue unavailable");
        }
    }
}
