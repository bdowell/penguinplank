using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Integrations.Worker;

namespace UnitTests.Integrations;

/// <summary>A recorded call to <see cref="IWorkLeaseStore.LeaseNextAsync"/>.</summary>
internal sealed record LeaseCall(
    string LeaseOwner,
    DateTimeOffset NowUtc,
    DateTimeOffset LeaseExpiresAtUtc,
    int BatchSize,
    int MaxTotalAttempts,
    ActorContext? Actor);

/// <summary>A recorded outcome write on <see cref="IWorkLeaseStore"/>.</summary>
internal sealed record OutcomeCall(
    string Method,
    LeasedWorkItem Item,
    string LeaseOwner,
    DateTimeOffset NowUtc,
    DateTimeOffset? RetryAtUtc,
    ActorContext? Actor,
    string? Cause = null);

/// <summary>
/// A hand-written <see cref="IWorkLeaseStore"/> that returns a scripted batch and records every call,
/// including the actor visible at the moment of the call.
/// </summary>
internal sealed class RecordingWorkLeaseStore : IWorkLeaseStore
{
    private readonly Func<ActorContext?> _currentActor;
    private readonly IReadOnlyList<LeasedWorkItem> _batch;

    public RecordingWorkLeaseStore(IReadOnlyList<LeasedWorkItem> batch, Func<ActorContext?>? currentActor = null)
    {
        _batch = batch;
        _currentActor = currentActor ?? (() => null);
    }

    public List<LeaseCall> Leases { get; } = [];

    public List<OutcomeCall> Outcomes { get; } = [];

    /// <summary>Lease renewals, as (item, new expiry, instant).</summary>
    public List<(LeasedWorkItem Item, DateTimeOffset ExpiresAtUtc, DateTimeOffset NowUtc)> Extensions { get; } = [];

    /// <summary>Items returned by <see cref="FindExpiredExhaustedAsync"/>.</summary>
    public List<LeasedWorkItem> StuckItems { get; } = [];

    /// <summary>Items passed to <see cref="AbandonExpiredAsync"/>.</summary>
    public List<OutcomeCall> ExpiredAbandons { get; } = [];

    /// <summary>The method names (for example "CompleteAsync") that report the lease as lost.</summary>
    public HashSet<string> LostMethods { get; } = [];

    /// <summary>Appends an ordered record of every store call for sequence assertions.</summary>
    public List<string> CallOrder { get; } = [];

    public Task<IReadOnlyList<LeasedWorkItem>> LeaseNextAsync(
        string leaseOwner,
        DateTimeOffset nowUtc,
        DateTimeOffset leaseExpiresAtUtc,
        int batchSize,
        int maxTotalAttempts,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Leases.Add(new LeaseCall(leaseOwner, nowUtc, leaseExpiresAtUtc, batchSize, maxTotalAttempts, _currentActor()));
        return Task.FromResult(_batch);
    }

    public Task<bool> CompleteAsync(
        LeasedWorkItem item, string leaseOwner, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        Outcomes.Add(new OutcomeCall(nameof(CompleteAsync), item, leaseOwner, nowUtc, null, _currentActor()));
        CallOrder.Add(nameof(CompleteAsync));
        return Task.FromResult(!LostMethods.Contains(nameof(CompleteAsync)));
    }

    public Task<bool> RescheduleAsync(
        LeasedWorkItem item,
        string leaseOwner,
        DateTimeOffset retryAtUtc,
        DateTimeOffset nowUtc,
        string redactedCause,
        CancellationToken cancellationToken)
    {
        Outcomes.Add(new OutcomeCall(nameof(RescheduleAsync), item, leaseOwner, nowUtc, retryAtUtc, _currentActor(), redactedCause));
        CallOrder.Add(nameof(RescheduleAsync));
        return Task.FromResult(!LostMethods.Contains(nameof(RescheduleAsync)));
    }

    public Task<bool> ExtendLeaseAsync(
        LeasedWorkItem item,
        string leaseOwner,
        DateTimeOffset leaseExpiresAtUtc,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        Extensions.Add((item, leaseExpiresAtUtc, nowUtc));
        CallOrder.Add(nameof(ExtendLeaseAsync));
        return Task.FromResult(!LostMethods.Contains(nameof(ExtendLeaseAsync)));
    }

    public Task<bool> AbandonAsync(
        LeasedWorkItem item,
        string leaseOwner,
        DateTimeOffset nowUtc,
        string redactedCause,
        CancellationToken cancellationToken)
    {
        Outcomes.Add(new OutcomeCall(nameof(AbandonAsync), item, leaseOwner, nowUtc, null, _currentActor(), redactedCause));
        CallOrder.Add(nameof(AbandonAsync));
        return Task.FromResult(!LostMethods.Contains(nameof(AbandonAsync)));
    }

    public Task<IReadOnlyList<LeasedWorkItem>> FindExpiredExhaustedAsync(
        DateTimeOffset nowUtc, int maxTotalAttempts, int limit, CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<LeasedWorkItem>>(StuckItems.ToList());
    }

    public Task<bool> AbandonExpiredAsync(
        LeasedWorkItem item, DateTimeOffset nowUtc, string redactedCause, CancellationToken cancellationToken)
    {
        ExpiredAbandons.Add(new OutcomeCall(nameof(AbandonExpiredAsync), item, string.Empty, nowUtc, null, _currentActor(), redactedCause));
        CallOrder.Add(nameof(AbandonExpiredAsync));
        return Task.FromResult(true);
    }

    public Task<bool> ReleaseAsync(
        LeasedWorkItem item, string leaseOwner, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        Outcomes.Add(new OutcomeCall(nameof(ReleaseAsync), item, leaseOwner, nowUtc, null, _currentActor()));
        CallOrder.Add(nameof(ReleaseAsync));
        return Task.FromResult(!LostMethods.Contains(nameof(ReleaseAsync)));
    }
}

/// <summary>An <see cref="IWorkItemDispatcher"/> whose result for each item the test scripts.</summary>
internal sealed class ScriptedDispatcher : IWorkItemDispatcher
{
    private readonly Func<LeasedWorkItem, DispatchOutcome> _script;
    private readonly Func<ActorContext?> _currentActor;

    public ScriptedDispatcher(Func<LeasedWorkItem, DispatchOutcome> script, Func<ActorContext?>? currentActor = null)
    {
        _script = script;
        _currentActor = currentActor ?? (() => null);
    }

    public List<LeasedWorkItem> Dispatched { get; } = [];

    public List<ActorContext?> ActorsSeen { get; } = [];

    public Task<DispatchOutcome> DispatchAsync(LeasedWorkItem item, CancellationToken cancellationToken)
    {
        Dispatched.Add(item);
        ActorsSeen.Add(_currentActor());
        return Task.FromResult(_script(item));
    }
}

/// <summary>An <see cref="IRetryScheduler"/> with a fixed delay and a fixed attempt limit.</summary>
internal sealed class FixedRetryScheduler : IRetryScheduler
{
    private readonly TimeSpan _delay;

    public FixedRetryScheduler(int maxTotalAttempts, TimeSpan delay)
    {
        MaxTotalAttempts = maxTotalAttempts;
        _delay = delay;
    }

    public int MaxTotalAttempts { get; }

    public TimeSpan? NextDelay(int attemptsMade) => attemptsMade < MaxTotalAttempts ? _delay : null;
}

/// <summary>An <see cref="IWorkItemDispatcher"/> whose asynchronous behavior the test scripts.</summary>
internal sealed class AsyncScriptedDispatcher : IWorkItemDispatcher
{
    private readonly Func<LeasedWorkItem, CancellationToken, Task<DispatchOutcome>> _script;

    public AsyncScriptedDispatcher(Func<LeasedWorkItem, CancellationToken, Task<DispatchOutcome>> script)
    {
        _script = script;
    }

    public Task<DispatchOutcome> DispatchAsync(LeasedWorkItem item, CancellationToken cancellationToken)
    {
        return _script(item, cancellationToken);
    }
}

/// <summary>An <see cref="IAbandonedWorkReporter"/> that records what it was asked to report.</summary>
internal sealed class RecordingAbandonedWorkReporter : IAbandonedWorkReporter
{
    private readonly List<string>? _sharedOrder;

    public RecordingAbandonedWorkReporter(List<string>? sharedOrder = null)
    {
        _sharedOrder = sharedOrder;
    }

    public List<(LeasedWorkItem Item, string Cause, DateTimeOffset NowUtc)> Reports { get; } = [];

    public Task ReportAsync(
        LeasedWorkItem item, string redactedCause, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        Reports.Add((item, redactedCause, nowUtc));
        _sharedOrder?.Add("Report");
        return Task.CompletedTask;
    }
}

/// <summary>An <see cref="IWorkerEventLog"/> that records every event as text.</summary>
internal sealed class RecordingWorkerEventLog : IWorkerEventLog
{
    public List<string> Events { get; } = [];

    public List<(LeasedWorkItem Item, string ExceptionType, string Cause)> DispatchFailures { get; } = [];

    public void DispatchFailed(LeasedWorkItem item, string exceptionType, string redactedCause)
    {
        DispatchFailures.Add((item, exceptionType, redactedCause));
        Events.Add("DispatchFailed");
    }

    public void DispatchTimedOut(LeasedWorkItem item, TimeSpan timeout) => Events.Add("DispatchTimedOut");

    public void LeaseLost(LeasedWorkItem item, string stage) => Events.Add("LeaseLost:" + stage);

    public void ItemAbandoned(LeasedWorkItem item, string redactedCause) => Events.Add("ItemAbandoned");
}
