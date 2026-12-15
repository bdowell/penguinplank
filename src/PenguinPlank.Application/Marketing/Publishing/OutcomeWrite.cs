using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// One claimed write that records an attempt's outcome and applies the matching status event in a single atomic
/// operation. The status event comes from <see cref="PublishRetryPolicy.ToEvent"/> or the Publisher's own decision, and
/// <see cref="OutcomeEventPairing"/> must allow it with the outcome: the constructor refuses a pair no attempt could
/// accept, and the store re-checks the pair against the stored attempt. The store applies the event through
/// <see cref="PublishStatusMachine"/>. Detail text is passed through
/// <see cref="PublishingRedactor"/> when the write is created, so unredacted text cannot reach a store.
/// </summary>
public sealed record OutcomeWrite
{
    /// <summary>Creates an outcome write.</summary>
    /// <param name="outcome">The attempt outcome; <see cref="AttemptOutcome.Pending"/> is not an outcome.</param>
    /// <param name="statusEvent">The status event to apply with the outcome.</param>
    /// <param name="recordedAtUtc">When the outcome was recorded, from the caller's <see cref="TimeProvider"/>.</param>
    /// <param name="holdReason">The hold reason, required when the event holds the job and not implied by the event.</param>
    /// <param name="nextAttemptAtUtc">The earliest time of the next attempt after a retry event, or <see langword="null"/>.</param>
    /// <param name="detail">Free text about the outcome. It is redacted here.</param>
    /// <param name="remoteIds">Remote identifiers to commit in the same operation, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="outcome"/> is <see cref="AttemptOutcome.Pending"/> or undefined, or <paramref name="statusEvent"/>
    /// is not an event <see cref="OutcomeEventPairing"/> allows with that outcome for any attempt.
    /// </exception>
    public OutcomeWrite(
        AttemptOutcome outcome,
        PublishEvent statusEvent,
        DateTimeOffset recordedAtUtc,
        HoldReason? holdReason = null,
        DateTimeOffset? nextAttemptAtUtc = null,
        string? detail = null,
        RemoteIdWrite? remoteIds = null)
    {
        if (outcome == AttemptOutcome.Pending || !Enum.IsDefined(outcome))
        {
            throw new ArgumentException("An outcome write needs a recorded outcome, not Pending.", nameof(outcome));
        }

        if (!OutcomeEventPairing.IsPossible(outcome, statusEvent, remoteIds?.PostId is not null))
        {
            throw new ArgumentException(
                "The status event does not belong with this outcome. See OutcomeEventPairing for the allowed pairs.",
                nameof(statusEvent));
        }

        Outcome = outcome;
        StatusEvent = statusEvent;
        RecordedAtUtc = recordedAtUtc;
        HoldReason = holdReason;
        NextAttemptAtUtc = nextAttemptAtUtc;
        DetailRedacted = detail is null ? null : PublishingRedactor.Redact(detail);
        RemoteIds = remoteIds;
    }

    /// <summary>Gets the attempt outcome.</summary>
    public AttemptOutcome Outcome { get; }

    /// <summary>Gets the status event.</summary>
    public PublishEvent StatusEvent { get; }

    /// <summary>Gets when the outcome was recorded.</summary>
    public DateTimeOffset RecordedAtUtc { get; }

    /// <summary>Gets the explicit hold reason, if any.</summary>
    public HoldReason? HoldReason { get; }

    /// <summary>Gets the earliest time of the next attempt, if any.</summary>
    public DateTimeOffset? NextAttemptAtUtc { get; }

    /// <summary>Gets the redacted detail text.</summary>
    public string? DetailRedacted { get; }

    /// <summary>Gets the remote identifiers committed with the outcome.</summary>
    public RemoteIdWrite? RemoteIds { get; }
}
