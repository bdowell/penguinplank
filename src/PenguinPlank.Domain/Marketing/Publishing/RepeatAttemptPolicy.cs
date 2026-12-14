namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Enforces Requirement 17.6: after a reconciliation read that succeeded and found no matching post, exactly one
/// automatic repeated attempt is allowed per platform per job. Pure; the status machine has no attempt history, so
/// this policy gates <see cref="PublishEvent.ReconcileNoMatch"/>.
/// </summary>
public static class RepeatAttemptPolicy
{
    /// <summary>Decides whether the current no-match reconciliation may be followed by a repeat attempt.</summary>
    /// <param name="platform">The platform being reconciled. Attempts of the other platform are ignored.</param>
    /// <param name="attempts">
    /// All attempts recorded for the job, as they stand before this reconciliation result is recorded. The caller
    /// records <see cref="AttemptOutcome.ReconciledNoMatch"/> on the reconciled attempt only after this decision
    /// allows the repeat.
    /// </param>
    /// <returns>
    /// <see cref="RepeatAttemptDecision.RepeatAllowed"/> when the platform has no earlier attempt with outcome
    /// <see cref="AttemptOutcome.ReconciledNoMatch"/>; otherwise <see cref="RepeatAttemptDecision.OwnerResolutionRequired"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="attempts"/> is <see langword="null"/>.</exception>
    public static RepeatAttemptDecision Decide(PublishingPlatform platform, IReadOnlyList<PublishAttemptRecord> attempts)
    {
        ArgumentNullException.ThrowIfNull(attempts);

        bool repeatAlreadyUsed = attempts.Any(attempt =>
            attempt.Platform == platform && attempt.Outcome == AttemptOutcome.ReconciledNoMatch);

        return repeatAlreadyUsed
            ? RepeatAttemptDecision.OwnerResolutionRequired
            : RepeatAttemptDecision.RepeatAllowed;
    }

    /// <summary>Maps a decision to the status-machine event to apply, or <see langword="null"/> when the job stays unknown.</summary>
    /// <param name="decision">The decision.</param>
    /// <returns><see cref="PublishEvent.ReconcileNoMatch"/> for a repeat; otherwise <see langword="null"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="decision"/> is not a defined value.</exception>
    public static PublishEvent? ToEvent(RepeatAttemptDecision decision)
    {
        return decision switch
        {
            RepeatAttemptDecision.RepeatAllowed => PublishEvent.ReconcileNoMatch,
            RepeatAttemptDecision.OwnerResolutionRequired => null,
            _ => throw new ArgumentOutOfRangeException(nameof(decision), decision, "Unknown repeat attempt decision."),
        };
    }
}
