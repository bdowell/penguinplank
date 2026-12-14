namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The remediation choices offered to the Owner for an out-of-range image.</summary>
public enum ImageRemediationKind
{
    /// <summary>An interactive crop with a preview.</summary>
    Crop,

    /// <summary>Padding with an Owner-selected background colour.</summary>
    Pad,

    /// <summary>Replacement of the photograph.</summary>
    Replace,
}
