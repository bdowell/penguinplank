namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The Instagram image limits. The values are bound from options with the G1 defaults.</summary>
/// <param name="MaximumBytes">The maximum encoded size in bytes.</param>
/// <param name="MinimumWidth">The minimum width in pixels, inclusive.</param>
/// <param name="MaximumWidth">The maximum width in pixels, inclusive.</param>
/// <param name="MinimumAspectRatio">The minimum width:height ratio, inclusive.</param>
/// <param name="MaximumAspectRatio">The maximum width:height ratio, inclusive.</param>
public sealed record InstagramImageLimits(
    long MaximumBytes,
    int MinimumWidth,
    int MaximumWidth,
    AspectRatio MinimumAspectRatio,
    AspectRatio MaximumAspectRatio)
{
    /// <summary>
    /// Gets the G1 defaults. Meta documents "8 MB" without stating the unit, so the decimal reading
    /// (8,000,000 bytes) is used because it satisfies both readings.
    /// </summary>
    public static InstagramImageLimits G1Defaults { get; } = new(
        8_000_000,
        320,
        1440,
        AspectRatio.FourToFive,
        AspectRatio.OnePointNineOneToOne);
}
