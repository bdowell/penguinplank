namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The container format of an image, detected from its signature and structure.</summary>
public enum ImageFileFormat
{
    /// <summary>The format could not be determined.</summary>
    Unknown,

    /// <summary>A standard baseline or progressive JPEG.</summary>
    Jpeg,

    /// <summary>A JPEG-based multi-picture (MPO) file, which Instagram does not accept.</summary>
    Mpo,

    /// <summary>A JPEG-based stereoscopic (JPS) file, which Instagram does not accept.</summary>
    Jps,

    /// <summary>A PNG image.</summary>
    Png,

    /// <summary>A WebP image.</summary>
    WebP,

    /// <summary>Any other recognized format.</summary>
    Other,
}
