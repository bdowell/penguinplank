using PenguinPlank.Application.Abstractions;

namespace PenguinPlank.Application.Integrations.Worker;

/// <summary>
/// An <see cref="IAbandonedWorkReporter"/> that records a one-item sync run and queues a
/// <c>SyncException</c> for it through <see cref="ISyncHistoryStore"/>, so the Owner sees the item
/// in the exception queue.
/// </summary>
public sealed class SyncExceptionAbandonedWorkReporter : IAbandonedWorkReporter
{
    private const string InboxName = "inbox";
    private const string OutboxName = "outbox";
    private const string RunResourcePrefix = "worker.";

    private readonly ISyncHistoryStore _historyStore;
    private readonly IIdentifierGenerator _identifiers;

    /// <summary>Creates the reporter.</summary>
    /// <param name="historyStore">The sync history persistence boundary.</param>
    /// <param name="identifiers">The identifier source for the run and exception.</param>
    public SyncExceptionAbandonedWorkReporter(ISyncHistoryStore historyStore, IIdentifierGenerator identifiers)
    {
        ArgumentNullException.ThrowIfNull(historyStore);
        ArgumentNullException.ThrowIfNull(identifiers);

        _historyStore = historyStore;
        _identifiers = identifiers;
    }

    /// <inheritdoc />
    public async Task ReportAsync(
        LeasedWorkItem item,
        string redactedCause,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        string kindName = item.Kind == WorkItemKind.Inbox ? InboxName : OutboxName;
        Guid runId = _identifiers.NewId();

        await _historyStore
            .BeginRunAsync(new NewSyncRun(runId, item.ConnectionId, RunResourcePrefix + kindName, nowUtc), cancellationToken)
            .ConfigureAwait(false);

        string error = SyncErrorRedactor.Redact(
            $"Work item abandoned after {item.AttemptNumber} attempts. Last error: {redactedCause}");
        var draft = new SyncExceptionDraft(_identifiers.NewId(), runId, $"{kindName}:{item.Id}", error, nowUtc);

        bool queued = await _historyStore.QueueExceptionAsync(draft, cancellationToken).ConfigureAwait(false);

        if (!queued)
        {
            throw new InvalidOperationException("The sync exception could not be queued because its run does not exist.");
        }

        await _historyStore
            .CompleteRunAsync(new SyncRunCompletion(runId, 0, 1, nowUtc, null), cancellationToken)
            .ConfigureAwait(false);
    }
}
