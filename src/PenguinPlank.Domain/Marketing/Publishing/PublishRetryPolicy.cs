namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Decides what follows an attempt outcome for one job and one destination (Requirements 17.1, 17.6, 17.9, 17.10 and
/// 17.22 to 17.28). The history distinguishes three kinds of attempt:
/// <list type="number">
/// <item><description>
/// <b>Preparation (pre-send) attempts</b>: <see cref="PublishAttemptRecord.PublishCallStartedAtUtc"/> is null (container
/// creation, image fetch, any failure before a publish call was sent). No post can exist, so a confirmed failure is
/// retried under its own bounded budget (<see cref="RetryLimits.MaxPreparationAttempts"/>) with
/// <see cref="RetryDecisionKind.RetryPreparation"/>, then <see cref="RetryDecisionKind.HoldRetriesExhausted"/>.
/// </description></item>
/// <item><description>
/// <b>Publication attempts</b>: <see cref="PublishAttemptRecord.PublishCallStartedAtUtc"/> is set. A confirmed refusal
/// (<see cref="AttemptOutcome.TransientFailure"/> or <see cref="AttemptOutcome.RateLimited"/>) may be retried in place
/// (<see cref="RetryDecisionKind.RetryPublication"/>) only while the automatic repeat is unspent (no attempt has
/// <see cref="AttemptOutcome.ReconciledNoMatch"/>) and the publication count is below
/// <see cref="RetryLimits.MaxPublicationAttempts"/>; otherwise the decision is
/// <see cref="RetryDecisionKind.HoldRetriesExhausted"/>.
/// </description></item>
/// <item><description>
/// <b>The single automatic repeat</b> that <see cref="RepeatAttemptPolicy"/> authorises after a confirmed
/// <see cref="AttemptOutcome.ReconciledNoMatch"/>. Once that outcome exists in the history, this policy never decides
/// another automatic publication attempt: a later confirmed refusal holds the job for the Owner, and a later uncertain
/// outcome decides Reconcile (after which <see cref="RepeatAttemptPolicy"/> requires the Owner).
/// </description></item>
/// </list>
/// An uncertain outcome (<see cref="AttemptOutcome.Pending"/>, <see cref="AttemptOutcome.TimeoutAfterSend"/>,
/// <see cref="AttemptOutcome.ConnectionLostAfterSend"/>, <see cref="AttemptOutcome.OutcomeUnknown"/> or an undefined value)
/// always decides <see cref="RetryDecisionKind.Reconcile"/>, never a retry. A retry is also never decided while any
/// attempt in the history has an unresolved uncertain outcome or a returned remote post id; only reconciliation resolves
/// uncertainty.
/// </summary>
public static class PublishRetryPolicy
{
    /// <summary>Decides what to do after the latest attempt.</summary>
    /// <param name="platform">The platform being decided; every attempt must belong to it.</param>
    /// <param name="attempts">
    /// All attempts recorded for ONE job and ONE destination of <paramref name="platform"/>, including the latest one
    /// with its outcome already recorded. The latest attempt (highest attempt number) is classified as a preparation
    /// or publication attempt by whether a publish call was started.
    /// </param>
    /// <param name="last">The outcome of the latest attempt; it must equal that attempt's recorded outcome.</param>
    /// <param name="limits">The two independent retry budgets.</param>
    /// <returns>The decision.</returns>
    /// <remarks>
    /// <see cref="AttemptOutcome.RateLimited"/> counts as a confirmed refusal only because its contract is that the
    /// response proves the call was refused. The gateway layer must classify a rate-limit or other response that may
    /// follow an accepted call as <see cref="AttemptOutcome.OutcomeUnknown"/>; this policy cannot tell them apart.
    /// A returned Instagram container id is not a post and does not block a retry; only a returned remote post id does.
    /// An abandoned attempt that never recorded an outcome (<see cref="AttemptOutcome.Pending"/>) stays unresolved, so
    /// the Application records a definite outcome on an attempt that a lease takeover re-ran safely.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="attempts"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limits"/> holds a maximum below 1 (for example <see langword="default"/>).</exception>
    /// <exception cref="ArgumentException">
    /// The history is empty, mixes jobs, platforms or destinations, repeats an attempt id or number, or its latest
    /// attempt's outcome differs from <paramref name="last"/>.
    /// </exception>
    public static RetryDecision Decide(
        PublishingPlatform platform,
        IReadOnlyList<PublishAttemptRecord> attempts,
        AttemptOutcome last,
        RetryLimits limits)
    {
        ArgumentNullException.ThrowIfNull(attempts);
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.MaxPreparationAttempts, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.MaxPublicationAttempts, 1);
        AttemptHistoryScope.EnsureSingleScope(platform, attempts);

        PublishAttemptRecord latest = FindLatest(attempts, last);

        if (attempts.Any(attempt => attempt.Outcome == AttemptOutcome.Succeeded) || last == AttemptOutcome.Succeeded)
        {
            return RetryDecision.AlreadyPublished;
        }

        return last switch
        {
            AttemptOutcome.TransientFailure or AttemptOutcome.RateLimited => DecideRefusal(attempts, latest, limits),
            AttemptOutcome.PlatformRejected or AttemptOutcome.InvalidToken => RetryDecision.GiveUp,
            _ => RetryDecision.Reconcile,
        };
    }

    /// <summary>
    /// Maps a decision to the status-machine event for the job's current status, so the Application cannot pick a
    /// wrong event (for example lease expiry for an ordinary refusal).
    /// </summary>
    /// <param name="current">The job's current status: <see cref="PublishStatus.Preparing"/> or <see cref="PublishStatus.Publishing"/>.</param>
    /// <param name="decision">The decision from <see cref="Decide"/>.</param>
    /// <returns>
    /// The event to apply, or <see langword="null"/> when no event applies: <see cref="RetryDecisionKind.AlreadyPublished"/>
    /// (nothing to apply), a decision that does not fit the status (for example a publication retry while Preparing),
    /// or <see cref="RetryDecisionKind.Reconcile"/> while Preparing (no outcome-unknown path exists before a publish
    /// call). The mapping for <see cref="PublishStatus.Publishing"/> is: RetryPublication to
    /// <see cref="PublishEvent.PublicationRefusedRetry"/>, HoldRetriesExhausted to
    /// <see cref="PublishEvent.PublicationRetriesExhausted"/>, GiveUp to <see cref="PublishEvent.PermanentFailure"/>,
    /// Reconcile to <see cref="PublishEvent.Uncertain"/>. For <see cref="PublishStatus.Preparing"/>: RetryPreparation to
    /// <see cref="PublishEvent.PreparationRetry"/>, HoldRetriesExhausted to
    /// <see cref="PublishEvent.PreparationRetriesExhausted"/>, GiveUp to <see cref="PublishEvent.PermanentFailure"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="decision"/> holds an undefined kind (including the retired value 0).</exception>
    public static PublishEvent? ToEvent(PublishStatus current, RetryDecision decision)
    {
        bool preparing = current == PublishStatus.Preparing;
        bool publishing = current == PublishStatus.Publishing;

        return decision.Kind switch
        {
            RetryDecisionKind.RetryPreparation => preparing ? PublishEvent.PreparationRetry : null,
            RetryDecisionKind.RetryPublication => publishing ? PublishEvent.PublicationRefusedRetry : null,
            RetryDecisionKind.HoldRetriesExhausted => preparing
                ? PublishEvent.PreparationRetriesExhausted
                : publishing ? PublishEvent.PublicationRetriesExhausted : null,
            RetryDecisionKind.GiveUp => preparing || publishing ? PublishEvent.PermanentFailure : null,
            RetryDecisionKind.Reconcile => publishing ? PublishEvent.Uncertain : null,
            RetryDecisionKind.AlreadyPublished => null,
            _ => throw new ArgumentOutOfRangeException(nameof(decision), decision.Kind, "Unknown retry decision kind."),
        };
    }

    private static PublishAttemptRecord FindLatest(IReadOnlyList<PublishAttemptRecord> attempts, AttemptOutcome last)
    {
        if (attempts.Count == 0)
        {
            throw new ArgumentException("The attempt history must include the attempt that produced the last outcome.", nameof(attempts));
        }

        if (attempts.Select(attempt => attempt.AttemptId).Distinct().Count() != attempts.Count
            || attempts.Select(attempt => attempt.AttemptNumber).Distinct().Count() != attempts.Count)
        {
            throw new ArgumentException("The attempt history must not repeat an attempt id or an attempt number.", nameof(attempts));
        }

        PublishAttemptRecord latest = attempts.MaxBy(attempt => attempt.AttemptNumber)!;
        if (latest.Outcome != last)
        {
            throw new ArgumentException("The last outcome must equal the recorded outcome of the latest attempt.", nameof(last));
        }

        return latest;
    }

    private static RetryDecision DecideRefusal(IReadOnlyList<PublishAttemptRecord> attempts, PublishAttemptRecord latest, RetryLimits limits)
    {
        bool anyRemotePostId = attempts.Any(attempt => !string.IsNullOrWhiteSpace(attempt.RemotePostId));
        bool anyUnresolved = attempts.Any(attempt => !IsResolved(attempt.Outcome));
        if (anyRemotePostId || anyUnresolved)
        {
            return RetryDecision.Reconcile;
        }

        if (!latest.IsPublicationAttempt)
        {
            int preparationCount = attempts.Count(attempt => !attempt.IsPublicationAttempt);
            return preparationCount < limits.MaxPreparationAttempts
                ? RetryDecision.RetryPreparation(preparationCount - 1)
                : RetryDecision.HoldRetriesExhausted;
        }

        bool repeatSpent = attempts.Any(attempt => attempt.Outcome == AttemptOutcome.ReconciledNoMatch);
        int publicationCount = attempts.Count(attempt => attempt.IsPublicationAttempt);
        return !repeatSpent && publicationCount < limits.MaxPublicationAttempts
            ? RetryDecision.RetryPublication(publicationCount - 1)
            : RetryDecision.HoldRetriesExhausted;
    }

    /// <summary>Whether an attempt outcome leaves no doubt about whether the attempt produced a post.</summary>
    private static bool IsResolved(AttemptOutcome outcome) =>
        outcome is AttemptOutcome.Succeeded
            or AttemptOutcome.TransientFailure
            or AttemptOutcome.RateLimited
            or AttemptOutcome.PlatformRejected
            or AttemptOutcome.InvalidToken
            or AttemptOutcome.ReconciledNoMatch;
}
