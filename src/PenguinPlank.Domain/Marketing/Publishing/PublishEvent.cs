namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// An event that can move a publish job between statuses. The numeric values are pinned. The caller decides, using
/// the eligibility and takeover policies and the current time, which event applies; the status machine has no clock.
/// </summary>
public enum PublishEvent
{
    /// <summary>The Owner confirmed a held job, the connection is Active and the planned time has not passed.</summary>
    Resume = 0,

    /// <summary>An Instagram job inside the container preparation window, before the planned instant, was claimed.</summary>
    ClaimForPreparation = 1,

    /// <summary>The planned instant was reached, within the late-start tolerance, and the job was claimed.</summary>
    ClaimForPublish = 2,

    /// <summary>The job is held. The reason is recorded separately as a <see cref="HoldReason"/>.</summary>
    Hold = 3,

    /// <summary>The Owner cancelled the job.</summary>
    Cancel = 4,

    /// <summary>An Instagram container id was committed and the claim released.</summary>
    ContainerReady = 5,

    /// <summary>The planned instant was reached and the publishing call is about to be sent.</summary>
    PublishStarted = 6,

    /// <summary>The lease expired and no publish call had been started.</summary>
    LeaseExpiredReRunSafe = 7,

    /// <summary>The lease expired while a started publish call had no recorded outcome.</summary>
    LeaseExpiredOutcomeUnknown = 8,

    /// <summary>The platform permanently rejected the call, or retries ended with a known failure.</summary>
    PermanentFailure = 9,

    /// <summary>The approval was invalidated while the job was preparing.</summary>
    Invalidated = 10,

    /// <summary>The platform returned a remote id for the published post.</summary>
    RemoteIdConfirmed = 11,

    /// <summary>A timeout or error occurred after the platform may have accepted the call.</summary>
    Uncertain = 12,

    /// <summary>The reconciler found the remote post.</summary>
    ReconcileMatched = 13,

    /// <summary>The reconciler read remote state successfully and found no matching post.</summary>
    ReconcileNoMatch = 14,

    /// <summary>The Owner marked the job as published.</summary>
    OwnerResolvedPublished = 15,

    /// <summary>The Owner marked the job as not published.</summary>
    OwnerResolvedNotPublished = 16,

    /// <summary>The Owner retried a failed job and the policy allows a new attempt.</summary>
    OwnerRetry = 17,

    /// <summary>A pre-send (preparation) attempt failed, no publish call was sent and the preparation budget allows another attempt: Preparing to Scheduled. Never applied after <see cref="PublishStarted"/>.</summary>
    PreparationRetry = 18,

    /// <summary>A sent publish call was confirmed refused (no acceptance), the automatic repeat is unspent and the publication budget allows another call: Publishing to Scheduled. Never applied from <see cref="PublishStatus.PublishingOutcomeUnknown"/>, and never used for an ambiguous response (that is <see cref="Uncertain"/>).</summary>
    PublicationRefusedRetry = 19,

    /// <summary>The preparation budget is spent: Preparing to Held with <see cref="HoldReason.RetriesExhausted"/>. The Owner decides; the job never resumes automatically.</summary>
    PreparationRetriesExhausted = 20,

    /// <summary>The publication budget is spent, or the single automatic repeat was already used and a later confirmed refusal occurred: Publishing to Held with <see cref="HoldReason.RetriesExhausted"/>. The Owner decides; the job never resumes automatically.</summary>
    PublicationRetriesExhausted = 21,
}
