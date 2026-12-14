namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Names a limit that an image can violate.</summary>
public enum ImageLimit
{
    /// <summary>The metadata is not usable (a non-positive dimension or a negative size).</summary>
    InvalidMetadata,

    /// <summary>The format is not an accepted format.</summary>
    Format,

    /// <summary>The encoded size exceeds the maximum.</summary>
    ByteSize,

    /// <summary>The width is below the minimum.</summary>
    MinimumWidth,

    /// <summary>The width is above the maximum.</summary>
    MaximumWidth,

    /// <summary>The aspect ratio is below the minimum (too tall).</summary>
    MinimumAspectRatio,

    /// <summary>The aspect ratio is above the maximum (too wide).</summary>
    MaximumAspectRatio,

    /// <summary>A single dimension exceeds the decode limit.</summary>
    DecodeDimension,

    /// <summary>The pixel count exceeds the decode limit.</summary>
    DecodePixelCount,

    /// <summary>The decoded memory size exceeds the decode limit.</summary>
    DecodedBytes,
}
