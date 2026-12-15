namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The outcome of <see cref="IPublishingApprovalStore.ApproveAsync"/>.</summary>
public enum ApproveOutcome
{
    /// <summary>The approval, its evidence row and its job were created and the approval is Approved.</summary>
    Approved = 0,

    /// <summary>A Pending or Approved approval already exists for the draft and platform. Nothing was written.</summary>
    LiveApprovalExists = 1,

    /// <summary>The prepared image does not exist or is already purged. Nothing was written.</summary>
    PreparedImageUnavailable = 2,

    /// <summary>An approval, job or evidence row with the supplied id already exists. Nothing was written.</summary>
    DuplicateId = 3,

    /// <summary>The evidence seed's width, height, size or MIME type differs from the stored prepared image. Nothing was written.</summary>
    EvidenceMismatch = 4,
}
