namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Limits on decoding a source image, evaluated from header metadata to refuse decompression bombs.</summary>
/// <param name="MaximumDimension">The maximum width or height in pixels.</param>
/// <param name="MaximumPixelCount">The maximum width times height.</param>
/// <param name="MaximumDecodedBytes">The maximum memory of the decoded bitmap in bytes.</param>
/// <param name="BytesPerPixel">The bytes a decoded pixel occupies.</param>
public sealed record ImageDecodeLimits(int MaximumDimension, long MaximumPixelCount, long MaximumDecodedBytes, int BytesPerPixel)
{
    /// <summary>Gets conservative defaults (40 megapixels at 4 bytes per pixel). These are implementation limits, not Meta limits.</summary>
    public static ImageDecodeLimits Default { get; } = new(16_384, 40_000_000, 160_000_000, 4);
}
