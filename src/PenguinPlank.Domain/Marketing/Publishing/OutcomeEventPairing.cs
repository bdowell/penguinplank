namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Defines which status events an attempt outcome may be written with. A store applies this rule to every claimed
/// outcome write, so a caller cannot pair an uncertain outcome with a retry event: a job whose publish call was sent and
/// whose outcome is uncertain can only move to <see cref="PublishStatus.PublishingOutcomeUnknown"/>, and only
/// reconciliation or the Owner moves it on. The pairs follow <see cref="PublishRetryPolicy.ToEvent"/>.
/// </summary>
/// <remarks>
/// <para>
/// The allowed pairs for a call that was sent (<c>publishCallStarted</c> is <see langword="true"/>) are:
/// <see cref="AttemptOutcome.Succeeded"/> with <see cref="PublishEvent.RemoteIdConfirmed"/> or
/// <see cref="PublishEvent.ReconcileMatched"/>; an uncertain outcome
/// (<see cref="AttemptOutcome.TimeoutAfterSend"/>, <see cref="AttemptOutcome.ConnectionLostAfterSend"/> or
/// <see cref="AttemptOutcome.OutcomeUnknown"/>) with <see cref="PublishEvent.Uncertain"/> only; a confirmed refusal
/// (<see cref="AttemptOutcome.TransientFailure"/> or <see cref="AttemptOutcome.RateLimited"/>) with
/// <see cref="PublishEvent.PublicationRefusedRetry"/> or <see cref="PublishEvent.PublicationRetriesExhausted"/>; and a
/// confirmed rejection (<see cref="AttemptOutcome.PlatformRejected"/> or <see cref="AttemptOutcome.InvalidToken"/>)
/// with <see cref="PublishEvent.PermanentFailure"/>.
/// </para>
/// <para>
/// The allowed pairs before a call was sent are: <see cref="AttemptOutcome.Succeeded"/> with
/// <see cref="PublishEvent.ContainerReady"/>; a confirmed refusal with <see cref="PublishEvent.PreparationRetry"/> or
/// <see cref="PublishEvent.PreparationRetriesExhausted"/>; a confirmed rejection with
/// <see cref="PublishEvent.PermanentFailure"/>; and a confirmed refusal or rejection with <see cref="PublishEvent.Hold"/> or
/// <see cref="PublishEvent.Invalidated"/>. Every other pair is refused, including every pair with
/// <see cref="AttemptOutcome.Pending"/> and <see cref="AttemptOutcome.ReconciledNoMatch"/>
/// (<see cref="PublishEvent.ReconcileNoMatch"/> has its own store operation) and every retry, give-up or hold event when a
/// remote post id exists, because a returned post id means the post may exist.
/// </para>
/// <para>
/// The status machine still decides whether the event is legal for the job's current status; this rule only ties the
/// outcome to the event.
/// </para>
/// </remarks>
public static class OutcomeEventPairing
{
    /// <summary>Whether an outcome may be written with an event, given what is known about the attempt.</summary>
    /// <param name="outcome">The outcome being recorded.</param>
    /// <param name="publishEvent">The status event written with the outcome.</param>
    /// <param name="publishCallStarted">Whether the attempt started a publish call (its call-started instant is set).</param>
    /// <param name="hasRemotePostId">Whether the attempt, job or write carries a remote post id.</param>
    /// <returns><see langword="true"/> when the pair is allowed; <see langword="false"/> for every other pair, including undefined values.</returns>
    public static bool IsAllowed(AttemptOutcome outcome, PublishEvent publishEvent, bool publishCallStarted, bool hasRemotePostId)
    {
        if (!Enum.IsDefined(outcome) || !Enum.IsDefined(publishEvent))
        {
            return false;
        }

        return publishEvent switch
        {
            PublishEvent.ContainerReady => outcome == AttemptOutcome.Succeeded && !publishCallStarted,
            PublishEvent.RemoteIdConfirmed or PublishEvent.ReconcileMatched => outcome == AttemptOutcome.Succeeded && publishCallStarted,
            PublishEvent.Uncertain => publishCallStarted && IsUncertain(outcome),
            PublishEvent.PreparationRetry or PublishEvent.PreparationRetriesExhausted =>
                !publishCallStarted && !hasRemotePostId && IsConfirmedRefusal(outcome),
            PublishEvent.PublicationRefusedRetry or PublishEvent.PublicationRetriesExhausted =>
                publishCallStarted && !hasRemotePostId && IsConfirmedRefusal(outcome),
            PublishEvent.PermanentFailure => !hasRemotePostId && IsConfirmedRejection(outcome),
            PublishEvent.Hold or PublishEvent.Invalidated =>
                !publishCallStarted && !hasRemotePostId && (IsConfirmedRefusal(outcome) || IsConfirmedRejection(outcome)),
            _ => false,
        };
    }

    /// <summary>
    /// Whether the pair is allowed for at least one state of the attempt. A write object uses this to refuse a pair that
    /// no attempt could accept; the store then applies <see cref="IsAllowed"/> to the stored attempt.
    /// </summary>
    /// <param name="outcome">The outcome being recorded.</param>
    /// <param name="publishEvent">The status event written with the outcome.</param>
    /// <param name="hasRemotePostId">Whether the write carries a remote post id.</param>
    /// <returns><see langword="true"/> when some attempt state allows the pair.</returns>
    public static bool IsPossible(AttemptOutcome outcome, PublishEvent publishEvent, bool hasRemotePostId) =>
        IsAllowed(outcome, publishEvent, publishCallStarted: true, hasRemotePostId)
        || IsAllowed(outcome, publishEvent, publishCallStarted: false, hasRemotePostId);

    /// <summary>Whether an outcome means the platform may have accepted the call.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns><see langword="true"/> for the three uncertain outcomes recorded after a send.</returns>
    public static bool IsUncertain(AttemptOutcome outcome) =>
        outcome is AttemptOutcome.TimeoutAfterSend or AttemptOutcome.ConnectionLostAfterSend or AttemptOutcome.OutcomeUnknown;

    private static bool IsConfirmedRefusal(AttemptOutcome outcome) =>
        outcome is AttemptOutcome.TransientFailure or AttemptOutcome.RateLimited;

    private static bool IsConfirmedRejection(AttemptOutcome outcome) =>
        outcome is AttemptOutcome.PlatformRejected or AttemptOutcome.InvalidToken;
}
