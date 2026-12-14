namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Decides what follows an attempt outcome. An outcome where the platform may have accepted the call always decides
/// <see cref="RetryDecisionKind.Reconcile"/>. A retry is possible only for a confirmed transient failure or rate limit,
/// with no remote id returned on any attempt of the platform, and below the attempt maximum. Each platform is decided
/// from its own attempts only.
/// </summary>
public static class PublishRetryPolicy
{
    /// <summary>Decides what to do after <paramref name="last"/>.</summary>
    /// <param name="platform">The platform being decided. Attempts of the other platform are ignored.</param>
    /// <param name="attempts">All attempts recorded for the job, including the one that produced <paramref name="last"/>.</param>
    /// <param name="last">The outcome of the most recent attempt.</param>
    /// <param name="maxAttempts">The maximum attempt count (the configured range is 1 to 10).</param>
    /// <returns>The decision.</returns>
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
        foreach (PublishAttemptRecord attempt in attempts)
        {
            if (attempt.Platform != platform)
            {
                continue;
            }

            attemptCount++;
            anySucceeded |= attempt.Outcome == AttemptOutcome.Succeeded;
            anyRemoteId |= attempt.HasRemoteId;
        }

        if (anySucceeded || last == AttemptOutcome.Succeeded)
        {
            return RetryDecision.AlreadyPublished;
        }

        return last switch
        {
            AttemptOutcome.TransientFailure or AttemptOutcome.RateLimited =>
                DecideRetry(attemptCount, anyRemoteId, maxAttempts),
            AttemptOutcome.PlatformRejected or AttemptOutcome.InvalidToken => RetryDecision.GiveUp,
            _ => RetryDecision.Reconcile,
        };
    }

    private static RetryDecision DecideRetry(int attemptCount, bool anyRemoteId, int maxAttempts)
    {
        if (anyRemoteId)
        {
            return RetryDecision.Reconcile;
        }

        return attemptCount < maxAttempts
            ? RetryDecision.RetryNow(Math.Max(attemptCount - 1, 0))
            : RetryDecision.GiveUp;
    }
}
