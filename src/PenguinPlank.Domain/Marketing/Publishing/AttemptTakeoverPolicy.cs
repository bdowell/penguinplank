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
    /// only when no publish call was started (at most a container creation is outstanding), otherwise
    /// <see cref="TakeoverDecision.OutcomeUnknown"/>.
    /// </returns>
    /// <remarks>
    /// A started publish call (Facebook photo post, Instagram container publish) is treated as possibly accepted
    /// whether or not the original worker is still running and whether or not the remote request is outstanding.
    /// A started call that already has a recorded outcome is also never <see cref="TakeoverDecision.ReRunSafe"/>:
    /// a recorded outcome belongs to the status machine, and a worker that finds the lease expired with a started
    /// call must reconcile, not publish again.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="attempt"/> is <see langword="null"/>.</exception>
    public static TakeoverDecision Decide(PublishAttemptRecord attempt, DateTimeOffset leaseExpiresUtc, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        if (now < leaseExpiresUtc)
        {
            return TakeoverDecision.LeaseHeld;
        }

        return attempt.PublishCallStartedAtUtc.HasValue
            ? TakeoverDecision.OutcomeUnknown
            : TakeoverDecision.ReRunSafe;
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
