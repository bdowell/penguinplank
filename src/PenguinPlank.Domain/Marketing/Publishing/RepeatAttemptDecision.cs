namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Whether a repeat publish attempt may follow a no-match reconciliation. The numeric values are pinned.</summary>
public enum RepeatAttemptDecision
{
    /// <summary>One automatic repeat attempt is allowed; apply <see cref="PublishEvent.ReconcileNoMatch"/>.</summary>
    RepeatAllowed = 0,

    /// <summary>
    /// The one automatic repeat of the platform was already used. The job stays
    /// <see cref="PublishStatus.PublishingOutcomeUnknown"/> and the Owner must review it (the existing
    /// reconciliation-required outcome; no new error code).
    /// </summary>
    OwnerResolutionRequired = 1,
}
