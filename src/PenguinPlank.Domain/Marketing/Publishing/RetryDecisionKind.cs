namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// What to do after an attempt outcome. The numeric values are pinned. Value 0 is retired: the former undifferentiated
/// "retry now" decision restored the exhausted automatic repeat budget, so it no longer exists and a default value maps
/// to no event.
/// </summary>
public enum RetryDecisionKind
{
    /// <summary>Read remote state before anything is repeated. A publish is never repeated blindly.</summary>
    Reconcile = 1,

    /// <summary>Stop automatic attempts with a permanent failure; the Owner decides.</summary>
    GiveUp = 2,

    /// <summary>This platform's post is already published; make no call.</summary>
    AlreadyPublished = 3,

    /// <summary>A pre-send (preparation) attempt failed and its own bounded budget allows another attempt after the backoff for <see cref="RetryDecision.BackoffStep"/>. No post can exist.</summary>
    RetryPreparation = 4,

    /// <summary>A confirmed refusal of a sent publish call may be retried in place after the backoff for <see cref="RetryDecision.BackoffStep"/>: the automatic repeat has not been spent and the publication budget allows it.</summary>
    RetryPublication = 5,

    /// <summary>The automatic budget for this kind of failure is spent. The job is Held with <see cref="HoldReason.RetriesExhausted"/> and the Owner decides; a held job never resumes automatically.</summary>
    HoldRetriesExhausted = 6,
}
