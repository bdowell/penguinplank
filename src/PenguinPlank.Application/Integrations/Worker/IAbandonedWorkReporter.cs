namespace PenguinPlank.Application.Integrations.Worker;

/// <summary>
/// The boundary that tells the Owner a work item will not be retried again (requirement 3.12,
/// 3.15).
/// </summary>
public interface IAbandonedWorkReporter
{
    /// <summary>Queues an exception for an item that has no attempts left.</summary>
    /// <param name="item">The item that was abandoned.</param>
    /// <param name="redactedCause">The last failure cause. Must already be redacted.</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the exception is queued.</returns>
    Task ReportAsync(LeasedWorkItem item, string redactedCause, DateTimeOffset nowUtc, CancellationToken cancellationToken);
}
