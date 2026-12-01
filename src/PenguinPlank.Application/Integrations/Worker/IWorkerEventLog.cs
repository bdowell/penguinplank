namespace PenguinPlank.Application.Integrations.Worker;

/// <summary>
/// The structured-event boundary for the Background_Worker. Every text parameter is already
/// redacted, so an implementation can write it to a log without further filtering.
/// </summary>
public interface IWorkerEventLog
{
    /// <summary>A dispatcher threw an exception (other than cancellation) for an item.</summary>
    /// <param name="item">The item.</param>
    /// <param name="exceptionType">The exception type name.</param>
    /// <param name="redactedCause">The redacted exception message.</param>
    void DispatchFailed(LeasedWorkItem item, string exceptionType, string redactedCause);

    /// <summary>A dispatch ran past the per-item timeout.</summary>
    /// <param name="item">The item.</param>
    /// <param name="timeout">The timeout that elapsed.</param>
    void DispatchTimedOut(LeasedWorkItem item, TimeSpan timeout);

    /// <summary>The worker no longer held the lease when it tried to write.</summary>
    /// <param name="item">The item.</param>
    /// <param name="stage">The step that found the lease lost, such as "completion".</param>
    void LeaseLost(LeasedWorkItem item, string stage);

    /// <summary>An item ran out of attempts and was reported to the exception queue.</summary>
    /// <param name="item">The item.</param>
    /// <param name="redactedCause">The redacted last failure cause.</param>
    void ItemAbandoned(LeasedWorkItem item, string redactedCause);
}
