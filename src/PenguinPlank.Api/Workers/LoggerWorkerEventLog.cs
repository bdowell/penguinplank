using PenguinPlank.Application.Integrations.Worker;

namespace PenguinPlank.Api.Workers;

/// <summary>
/// The <see cref="IWorkerEventLog"/> that writes structured worker events to <see cref="ILogger"/>.
/// Every cause it receives is already redacted, and it logs no payload reference.
/// </summary>
public sealed partial class LoggerWorkerEventLog : IWorkerEventLog
{
    private readonly ILogger<LoggerWorkerEventLog> _logger;

    /// <summary>Creates the event log.</summary>
    /// <param name="logger">The logger.</param>
    public LoggerWorkerEventLog(ILogger<LoggerWorkerEventLog> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);

        _logger = logger;
    }

    /// <inheritdoc />
    public void DispatchFailed(LeasedWorkItem item, string exceptionType, string redactedCause)
    {
        ArgumentNullException.ThrowIfNull(item);

        LogDispatchFailed(item.Kind, item.Id, item.ConnectionId, item.AttemptNumber, exceptionType, redactedCause);
    }

    /// <inheritdoc />
    public void DispatchTimedOut(LeasedWorkItem item, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(item);

        LogDispatchTimedOut(item.Kind, item.Id, item.ConnectionId, item.AttemptNumber, timeout.TotalSeconds);
    }

    /// <inheritdoc />
    public void LeaseLost(LeasedWorkItem item, string stage)
    {
        ArgumentNullException.ThrowIfNull(item);

        LogLeaseLost(item.Kind, item.Id, item.ConnectionId, item.AttemptNumber, stage);
    }

    /// <inheritdoc />
    public void ItemAbandoned(LeasedWorkItem item, string redactedCause)
    {
        ArgumentNullException.ThrowIfNull(item);

        LogItemAbandoned(item.Kind, item.Id, item.ConnectionId, item.AttemptNumber, redactedCause);
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Worker dispatch failed for {Kind} item {ItemId} (connection {ConnectionId}, attempt {Attempt}): {ExceptionType}: {Cause}")]
    private partial void LogDispatchFailed(
        WorkItemKind kind, Guid itemId, Guid connectionId, int attempt, string exceptionType, string cause);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Worker dispatch timed out for {Kind} item {ItemId} (connection {ConnectionId}, attempt {Attempt}) after {TimeoutSeconds} s.")]
    private partial void LogDispatchTimedOut(
        WorkItemKind kind, Guid itemId, Guid connectionId, int attempt, double timeoutSeconds);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Worker lost the lease on {Kind} item {ItemId} (connection {ConnectionId}, attempt {Attempt}) before {Stage}; the new holder owns the result.")]
    private partial void LogLeaseLost(WorkItemKind kind, Guid itemId, Guid connectionId, int attempt, string stage);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Worker abandoned {Kind} item {ItemId} (connection {ConnectionId}) after {Attempt} attempts and queued an exception: {Cause}")]
    private partial void LogItemAbandoned(WorkItemKind kind, Guid itemId, Guid connectionId, int attempt, string cause);
}
