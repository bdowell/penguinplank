using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.Integrations.Worker;
using PenguinPlank.Domain.Integrations;

namespace UnitTests.Integrations;

/// <summary>
/// Tests that an abandoned work item becomes one run plus one queued, redacted sync exception for
/// the Owner (requirement 3.12).
/// </summary>
public class SyncExceptionAbandonedWorkReporterTests
{
    private static readonly DateTimeOffset s_now = new(2025, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReportAsync_AbandonedItem_RecordsRunQueuesRedactedExceptionAndClosesRunAsync()
    {
        var item = new LeasedWorkItem(WorkItemKind.Outbox, Guid.NewGuid(), Guid.NewGuid(), "payload-1", 3);
        var store = new FakeHistoryStore();
        var reporter = new SyncExceptionAbandonedWorkReporter(store, new SequentialIdentifiers());

        await reporter.ReportAsync(item, "HttpRequestException: token=abc123 rejected", s_now, CancellationToken.None);

        NewSyncRun run = Assert.Single(store.Runs);
        Assert.Equal(item.ConnectionId, run.ConnectionId);
        Assert.Equal("worker.outbox", run.Resource);
        SyncExceptionDraft draft = Assert.Single(store.Exceptions);
        Assert.Equal(run.Id, draft.SyncRunId);
        Assert.Equal($"outbox:{item.Id}", draft.AffectedResource);
        Assert.Contains("3 attempts", draft.RedactedError);
        Assert.DoesNotContain("abc123", draft.RedactedError);
        Assert.Equal(s_now, draft.CreatedAtUtc);
        SyncRunCompletion completion = Assert.Single(store.Completions);
        Assert.Equal(run.Id, completion.RunId);
        Assert.Equal(1, completion.FailedCount);
        Assert.Null(completion.LastSuccessAtUtc);
    }

    [Fact]
    public async Task ReportAsync_RunMissingWhenQueueing_ThrowsAsync()
    {
        var item = new LeasedWorkItem(WorkItemKind.Inbox, Guid.NewGuid(), Guid.NewGuid(), "payload-1", 3);
        var store = new FakeHistoryStore { QueueResult = false };
        var reporter = new SyncExceptionAbandonedWorkReporter(store, new SequentialIdentifiers());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => reporter.ReportAsync(item, "cause", s_now, CancellationToken.None));
    }

    private sealed class SequentialIdentifiers : IIdentifierGenerator
    {
        private int _next;

        public Guid NewId() => new(++_next, 0, 0, new byte[8]);
    }

    private sealed class FakeHistoryStore : ISyncHistoryStore
    {
        public bool QueueResult { get; init; } = true;

        public List<NewSyncRun> Runs { get; } = [];

        public List<SyncExceptionDraft> Exceptions { get; } = [];

        public List<SyncRunCompletion> Completions { get; } = [];

        public Task BeginRunAsync(NewSyncRun run, CancellationToken cancellationToken)
        {
            Runs.Add(run);
            return Task.CompletedTask;
        }

        public Task<bool> CompleteRunAsync(SyncRunCompletion completion, CancellationToken cancellationToken)
        {
            Completions.Add(completion);
            return Task.FromResult(true);
        }

        public Task<bool> QueueExceptionAsync(SyncExceptionDraft exception, CancellationToken cancellationToken)
        {
            Exceptions.Add(exception);
            return Task.FromResult(QueueResult);
        }

        public Task<SyncExceptionRecord?> GetExceptionAsync(Guid exceptionId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> SetExceptionStatusAsync(
            Guid exceptionId, SyncExceptionStatus status, DateTimeOffset nowUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<SyncExceptionRecord>> ListUnresolvedExceptionsAsync(
            Guid connectionId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<SyncHistorySummary?> GetSummaryAsync(Guid connectionId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
