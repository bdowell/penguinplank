using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The typed result of a publishing store write. A result other than <see cref="StoreWriteStatus.Ok"/> means the
/// write had no effect at all: composite writes are all-or-nothing.
/// </summary>
public sealed record StoreWriteResult
{
    private StoreWriteResult(StoreWriteStatus status, PublishStatus? jobStatus, string? message)
    {
        Status = status;
        JobStatus = jobStatus;
        Message = message;
    }

    /// <summary>Gets the outcome class.</summary>
    public StoreWriteStatus Status { get; }

    /// <summary>Gets the job status after the write, when the write concerned a job and it succeeded; otherwise the current status when known.</summary>
    public PublishStatus? JobStatus { get; }

    /// <summary>Gets a caller-safe message for a rejection, or <see langword="null"/> on success.</summary>
    public string? Message { get; }

    /// <summary>Gets a value indicating whether the write was applied.</summary>
    public bool IsOk => Status == StoreWriteStatus.Ok;

    /// <summary>Creates a success result.</summary>
    /// <param name="jobStatus">The job status after the write, if any.</param>
    /// <returns>The result.</returns>
    public static StoreWriteResult Ok(PublishStatus? jobStatus = null) => new(StoreWriteStatus.Ok, jobStatus, null);

    /// <summary>Creates a stale-claim result.</summary>
    /// <returns>The result.</returns>
    public static StoreWriteResult LeaseLost() =>
        new(StoreWriteStatus.LeaseLost, null, "The claim is no longer current.");

    /// <summary>Creates a conflict result.</summary>
    /// <param name="message">A caller-safe message.</param>
    /// <returns>The result.</returns>
    public static StoreWriteResult Conflict(string message) => new(StoreWriteStatus.Conflict, null, message);

    /// <summary>Creates a not-found result.</summary>
    /// <param name="message">A caller-safe message.</param>
    /// <returns>The result.</returns>
    public static StoreWriteResult NotFound(string message) => new(StoreWriteStatus.NotFound, null, message);

    /// <summary>Creates a repeat-budget-spent result.</summary>
    /// <returns>The result.</returns>
    public static StoreWriteResult RepeatBudgetSpent() =>
        new(StoreWriteStatus.RepeatBudgetSpent, null, "The single automatic repeat for this job and destination is already spent.");

    /// <summary>Creates an illegal-transition result from a status machine rejection.</summary>
    /// <param name="rejection">The rejected transition.</param>
    /// <returns>The result.</returns>
    public static StoreWriteResult IllegalTransition(PublishTransitionResult rejection)
    {
        ArgumentNullException.ThrowIfNull(rejection);
        return new(StoreWriteStatus.IllegalTransition, rejection.From, rejection.RejectionMessage);
    }

    /// <summary>Creates an invalid-request result.</summary>
    /// <param name="message">A caller-safe message.</param>
    /// <returns>The result.</returns>
    public static StoreWriteResult Invalid(string message) => new(StoreWriteStatus.Invalid, null, message);
}
