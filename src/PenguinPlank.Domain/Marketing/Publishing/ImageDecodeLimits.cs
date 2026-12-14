namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Limits on decoding a source image, evaluated from header metadata to refuse decompression bombs. Every limit must be
/// positive; the constructor rejects anything else so a bad configuration fails closed instead of skipping a check.
/// </summary>
public sealed record ImageDecodeLimits
{
    /// <summary>Initializes a new instance of the <see cref="ImageDecodeLimits"/> class.</summary>
    /// <param name="maximumDimension">The maximum width or height in pixels, greater than zero.</param>
    /// <param name="maximumPixelCount">The maximum width times height, greater than zero.</param>
    /// <param name="maximumDecodedBytes">The maximum memory of the decoded bitmap in bytes, greater than zero.</param>
    /// <param name="bytesPerPixel">The bytes a decoded pixel occupies, greater than zero.</param>
    /// <exception cref="ArgumentOutOfRangeException">Any argument is zero or negative.</exception>
    public ImageDecodeLimits(int maximumDimension, long maximumPixelCount, long maximumDecodedBytes, int bytesPerPixel)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maximumDimension, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maximumPixelCount, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maximumDecodedBytes, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(bytesPerPixel, 0);
        MaximumDimension = maximumDimension;
        MaximumPixelCount = maximumPixelCount;
        MaximumDecodedBytes = maximumDecodedBytes;
        BytesPerPixel = bytesPerPixel;
    }

    /// <summary>Gets conservative defaults (40 megapixels at 4 bytes per pixel). These are implementation limits, not Meta limits.</summary>
    public static ImageDecodeLimits Default { get; } = new(16_384, 40_000_000, 160_000_000, 4);

    /// <summary>Gets the maximum width or height in pixels.</summary>
    public int MaximumDimension { get; }

    /// <summary>Gets the maximum width times height.</summary>
    public long MaximumPixelCount { get; }

    /// <summary>Gets the maximum memory of the decoded bitmap in bytes.</summary>
    public long MaximumDecodedBytes { get; }

    /// <summary>Gets the bytes a decoded pixel occupies.</summary>
    public int BytesPerPixel { get; }
}
