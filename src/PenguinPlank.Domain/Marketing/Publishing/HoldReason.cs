namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Why a publish job is <see cref="PublishStatus.Held"/>. A hold reason is a value stored beside the status; it is
/// never a status of its own. This is the single publishing hold-reason definition. Stored as the member name; the
/// numeric values are pinned and must not change.
/// </summary>
public enum HoldReason
{
    /// <summary>Publishing is switched off by configuration, so no call is made (Requirement 12.5).</summary>
    PublishingDisabled = 0,

    /// <summary>The platform connection needs renewal, so unpublished jobs for it are held (Requirement 5.5).</summary>
    ConnectionNeedsRenewal = 1,

    /// <summary>The platform posting quota is used up; the job waits for the quota window to reset (Requirement 16.3).</summary>
    QuotaExhausted = 2,

    /// <summary>The quota read failed, so no quota is assumed and the job is held (Requirement 16.4).</summary>
    QuotaReadFailed = 3,

    /// <summary>The planned time passed by more than the late-start tolerance. Shown as "Needs Owner decision: missed" (Requirement 14.5).</summary>
    MissedPost = 4,

    /// <summary>The stale-content policy blocked the call; the Owner must approve again (Requirement 27.9).</summary>
    StaleContent = 5,

    /// <summary>The stored prepared-image bytes no longer hash to the approved checksum; no call was made (Requirement 15.1).</summary>
    ImageChecksumMismatch = 6,

    /// <summary>The approval was invalidated by a later change, so the job cannot run until a new approval replaces it (Requirement 13).</summary>
    ApprovalInvalidated = 7,

    /// <summary>The Owner disconnected the platform, so every unpublished job was held (Requirement 4.11).</summary>
    OwnerDisconnected = 8,

    /// <summary>
    /// Automatic retries reached the configured attempt maximum, so the job waits for the Owner (Requirement 17.10).
    /// The status machine allows <see cref="PublishEvent.Hold"/> only from <see cref="PublishStatus.Scheduled"/> and
    /// <see cref="PublishStatus.Preparing"/>, as in the design table; the Application layer records this reason when it
    /// holds a job from one of those statuses at the persistence boundary. The machine has no Hold from Publishing or Failed.
    /// </summary>
    RetriesExhausted = 9,
}
