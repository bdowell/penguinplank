namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Why a remediation plan was rejected.</summary>
public enum ImageRemediationRejectionReason
{
    /// <summary>The image metadata is not usable.</summary>
    InvalidMetadata,

    /// <summary>The source exceeds the decode limits.</summary>
    DecodeLimitExceeded,

    /// <summary>The image is not out of range, so no remediation applies.</summary>
    NotOutOfRange,

    /// <summary>The crop box is empty or outside the image.</summary>
    InvalidCropBox,

    /// <summary>The planned output would still violate a limit.</summary>
    LimitViolated,
}
