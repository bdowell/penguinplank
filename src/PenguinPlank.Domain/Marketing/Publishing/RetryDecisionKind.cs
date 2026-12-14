namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>What to do after an attempt outcome. The numeric values are pinned.</summary>
public enum RetryDecisionKind
{
    /// <summary>Make another attempt after the backoff for <see cref="RetryDecision.BackoffStep"/>.</summary>
    RetryNow = 0,

    /// <summary>Read remote state before anything is repeated. A publish is never repeated blindly.</summary>
    Reconcile = 1,

    /// <summary>Stop automatic attempts; the Owner decides.</summary>
    GiveUp = 2,

    /// <summary>This platform's post is already published; make no call.</summary>
    AlreadyPublished = 3,
}
