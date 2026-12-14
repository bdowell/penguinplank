namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>What kind of record refers to a prepared image.</summary>
public enum ImageReferenceKind
{
    /// <summary>A publish job.</summary>
    PublishJob = 0,

    /// <summary>An approval.</summary>
    Approval = 1,

    /// <summary>A delivery link that serves the image to the platform.</summary>
    DeliveryLink = 2,

    /// <summary>A retry that is queued or running.</summary>
    ActiveRetry = 3,

    /// <summary>Any other retained dependency on the image.</summary>
    OtherDependency = 4,
}
