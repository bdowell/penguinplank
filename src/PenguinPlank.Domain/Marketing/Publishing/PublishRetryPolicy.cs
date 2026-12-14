namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Decides what follows an attempt outcome. An outcome where the platform may have accepted the call always decides
/// <see cref="RetryDecisionKind.Reconcile"/>. A retry is possible only for a confirmed transient failure or rate limit,
/// with no remote id returned on any attempt of the platform, no unresolved uncertain attempt of the platform in the
/// history, and below the attempt maximum. Each platform is decided from its own attempts only.
/// </summary>
/// <remarks>
/// An earlier uncertain outcome is never cleared by a later confirmed failure: only reconciliation resolves it, by
/// recording <see cref="AttemptOutcome.ReconciledNoMatch"/> (or a match). An outcome that is not one of the defined
/// resolved outcomes is treated as unresolved.
/// </remarks>
public static class PublishRetryPolicy
{
    /// <summary>Decides what to do after <paramref name="last"/>.</summary>
    /// <param name="platform">The platform being decided. Attempts of the other platform are ignored.</param>
    /// <param name="attempts">
    /// All attempts recorded for the job, including the one that produced <paramref name="last"/>, with that attempt's
    /// outcome already recorded (a record still <see cref="AttemptOutcome.Pending"/> counts as unresolved).
    /// </param>
    /// <param name="last">The outcome of the most recent attempt.</param>
    /// <param name="maxAttempts">The maximum attempt count (the configured range is 1 to 10).</param>
    /// <returns>The decision.</returns>
    /// <remarks>
    /// <see cref="AttemptOutcome.RateLimited"/> counts as a confirmed transient failure only because its contract is
    /// that the response proves the call was refused. The gateway layer must classify a rate-limit or other response
    /// that may follow an accepted call as <see cref="AttemptOutcome.OutcomeUnknown"/>; this policy cannot tell them apart.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="attempts"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxAttempts"/> is less than 1.</exception>
    public static RetryDecision Decide(
        PublishingPlatform platform,
        IReadOnlyList<PublishAttemptRecord> attempts,
        AttemptOutcome last,
        int maxAttempts)
    {
        ArgumentNullException.ThrowIfNull(attempts);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);

        int attemptCount = 0;
        bool anySucceeded = false;
        bool anyRemoteId = false;
        bool anyUnresolved = false;
        foreach (PublishAttemptRecord attempt in attempts)
        {
            if (attempt.Platform != platform)
            {
                continue;
            }

            attemptCount++;
            anySucceeded |= attempt.Outcome == AttemptOutcome.Succeeded;
            anyRemoteId |= attempt.HasRemoteId;
            anyUnresolved |= !IsResolved(attempt.Outcome);
        }

        if (anySucceeded || last == AttemptOutcome.Succeeded)
        {
            return RetryDecision.AlreadyPublished;
        }

        return last switch
        {
            AttemptOutcome.TransientFailure or AttemptOutcome.RateLimited =>
                DecideRetry(attemptCount, anyRemoteId || anyUnresolved, maxAttempts),
            AttemptOutcome.PlatformRejected or AttemptOutcome.InvalidToken => RetryDecision.GiveUp,
            _ => RetryDecision.Reconcile,
        };
    }

    /// <summary>Whether an attempt outcome leaves no doubt about whether the attempt produced a post.</summary>
    private static bool IsResolved(AttemptOutcome outcome) =>
        outcome is AttemptOutcome.Succeeded
            or AttemptOutcome.TransientFailure
            or AttemptOutcome.RateLimited
            or AttemptOutcome.PlatformRejected
            or AttemptOutcome.InvalidToken
            or AttemptOutcome.ReconciledNoMatch;

    private static RetryDecision DecideRetry(int attemptCount, bool mustReconcile, int maxAttempts)
    {
        if (mustReconcile)
        {
            return RetryDecision.Reconcile;
        }

        return attemptCount < maxAttempts
            ? RetryDecision.RetryNow(Math.Max(attemptCount - 1, 0))
            : RetryDecision.GiveUp;
    }
}
