namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>A reason a prepared image must be kept.</summary>
public enum PurgeRetentionReason
{
    /// <summary>The image bytes were already purged.</summary>
    AlreadyPurged = 0,

    /// <summary>A referencing job is not Published or Cancelled. This includes Failed jobs the Owner has not cancelled or resolved.</summary>
    JobNotTerminal = 1,

    /// <summary>A referencing job is in <see cref="PublishStatus.PublishingOutcomeUnknown"/>.</summary>
    JobOutcomeUnknown = 2,

    /// <summary>A referencing job is Scheduled, Held, Preparing or Publishing.</summary>
    ActiveJob = 3,

    /// <summary>A retry that references the image is queued or running.</summary>
    ActiveRetry = 4,

    /// <summary>A terminal job's time plus the retention period has not passed, or its terminal time is unknown.</summary>
    RetentionNotElapsed = 5,

    /// <summary>An approval that references the image is Pending.</summary>
    ApprovalPending = 6,

    /// <summary>A delivery link that references the image has not expired.</summary>
    DeliveryLinkUnexpired = 7,

    /// <summary>Another retained dependency references the image.</summary>
    OtherDependency = 8,

    /// <summary>An Approved approval that references the image has no associated job yet, so nothing protects the image. This is a fail-closed guard; approving creates the job in the same transaction.</summary>
    ApprovedWithoutJob = 9,
}
