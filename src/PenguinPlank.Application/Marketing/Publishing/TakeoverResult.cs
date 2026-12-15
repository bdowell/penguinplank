using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The result of <see cref="IPublishJobStore.TryTakeOverExpiredLeaseAsync"/>.</summary>
/// <param name="Outcome">The outcome.</param>
/// <param name="AbandonedAttempt">The attempt as read at the moment of the takeover, before it was settled; <see langword="null"/> when the job or attempt was not found.</param>
/// <param name="JobStatus">The job status after the takeover, or the current status for a refusal when known.</param>
/// <param name="NewFencingToken">The incremented fencing token after a takeover; <see langword="null"/> for a refusal. Any worker still holding the old token now receives <see cref="StoreWriteStatus.LeaseLost"/>.</param>
/// <param name="Message">A caller-safe message for a refusal.</param>
public sealed record TakeoverResult(
    TakeoverOutcome Outcome,
    PublishAttemptRecord? AbandonedAttempt,
    PublishStatus? JobStatus,
    long? NewFencingToken,
    string? Message)
{
    /// <summary>Gets a value indicating whether the takeover was applied.</summary>
    public bool IsTakenOver => Outcome == TakeoverOutcome.TakenOver;
}
