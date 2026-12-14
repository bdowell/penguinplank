namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Decides what a second worker may do with a claimed attempt. Pure: the clock is an input. The safety rule is that
/// lease expiry alone never permits a repeat of a potentially successful publication.
/// </summary>
public static class AttemptTakeoverPolicy
{
    /// <summary>
    /// Decides the takeover outcome. The lease is expired when <paramref name="now"/> is greater than or equal to
    /// <paramref name="leaseExpiresUtc"/>; at exactly the expiry instant the lease is no longer held.
    /// </summary>
    /// <param name="attempt">The current attempt of one platform.</param>
    /// <param name="leaseExpiresUtc">The instant the lease expires.</param>
    /// <param name="now">The current instant.</param>
    /// <returns>
    /// <see cref="TakeoverDecision.LeaseHeld"/> before expiry. After expiry, <see cref="TakeoverDecision.ReRunSafe"/>
    /// only when no publish call was started and the record is consistent with that (at most a container creation is
    /// outstanding), otherwise
    /// <see cref="TakeoverDecision.OutcomeUnknown"/>.
    /// </returns>
    /// <remarks>
    /// A started publish call (Facebook photo post, Instagram container publish) is treated as possibly accepted
    /// whether or not the original worker is still running and whether or not the remote request is outstanding.
    /// A started call that already has a recorded outcome is also never <see cref="TakeoverDecision.ReRunSafe"/>:
    /// a recorded outcome belongs to the status machine, and a worker that finds the lease expired with a started
    /// call must reconcile, not publish again. An inconsistent record without a call start (a recorded
    /// <see cref="AttemptOutcome.TimeoutAfterSend"/>, <see cref="AttemptOutcome.ConnectionLostAfterSend"/>,
    /// <see cref="AttemptOutcome.OutcomeUnknown"/>, <see cref="AttemptOutcome.Succeeded"/> or an undefined outcome, or a
    /// returned remote post id) also yields <see cref="TakeoverDecision.OutcomeUnknown"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="attempt"/> is <see langword="null"/>.</exception>
    public static TakeoverDecision Decide(PublishAttemptRecord attempt, DateTimeOffset leaseExpiresUtc, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        if (now < leaseExpiresUtc)
        {
            return TakeoverDecision.LeaseHeld;
        }

        return attempt.PublishCallStartedAtUtc.HasValue || IsInconsistentWithNoPublishCall(attempt)
            ? TakeoverDecision.OutcomeUnknown
            : TakeoverDecision.ReRunSafe;
    }

    /// <summary>
    /// A record with no publish call start can be re-run only when its recorded outcome is "none yet" or a definite
    /// no-post outcome and no post id was returned. Any other record is inconsistent (a send-time outcome, a
    /// success, a post id or an undefined outcome without a call start) and fails closed.
    /// </summary>
    private static bool IsInconsistentWithNoPublishCall(PublishAttemptRecord attempt)
    {
        bool outcomeAllowsReRun = attempt.Outcome is AttemptOutcome.Pending
            or AttemptOutcome.TransientFailure
            or AttemptOutcome.RateLimited
            or AttemptOutcome.PlatformRejected
            or AttemptOutcome.InvalidToken
            or AttemptOutcome.ReconciledNoMatch;

        return !outcomeAllowsReRun || !string.IsNullOrWhiteSpace(attempt.RemotePostId);
    }

    /// <summary>
    /// Maps a takeover decision to the status-machine event to apply, or <see langword="null"/> when nothing applies.
    /// </summary>
    /// <param name="decision">The takeover decision.</param>
    /// <returns>The event, or <see langword="null"/> for <see cref="TakeoverDecision.LeaseHeld"/>.</returns>
    public static PublishEvent? ToEvent(TakeoverDecision decision)
    {
        return decision switch
        {
            TakeoverDecision.LeaseHeld => null,
            TakeoverDecision.ReRunSafe => PublishEvent.LeaseExpiredReRunSafe,
            TakeoverDecision.OutcomeUnknown => PublishEvent.LeaseExpiredOutcomeUnknown,
            _ => throw new ArgumentOutOfRangeException(nameof(decision), decision, "Unknown takeover decision."),
        };
    }

    /// <summary>
    /// Returns the Instagram container id a re-run must reuse and reconcile instead of creating another container,
    /// or <see langword="null"/> when none was returned (or the platform has no container step).
    /// </summary>
    /// <param name="attempt">The attempt being taken over.</param>
    /// <returns>The container id to reuse, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="attempt"/> is <see langword="null"/>.</exception>
    public static string? ContainerIdToReuse(PublishAttemptRecord attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        return attempt.Platform == PublishingPlatform.Instagram && !string.IsNullOrWhiteSpace(attempt.RemoteContainerId)
            ? attempt.RemoteContainerId
            : null;
    }
}
