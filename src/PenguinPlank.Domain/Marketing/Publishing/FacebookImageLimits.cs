namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The Facebook image limits. A null value means the limit is unverified (G1 left it unresolved) and is not evaluated.
/// </summary>
/// <param name="AcceptedFormats">The accepted formats, or null when unverified.</param>
/// <param name="MaximumBytes">The maximum encoded size in bytes, or null when unverified.</param>
/// <param name="MinimumWidth">The minimum width in pixels, inclusive, or null when unverified.</param>
/// <param name="MaximumWidth">The maximum width in pixels, inclusive, or null when unverified.</param>
/// <param name="MinimumAspectRatio">The minimum width:height ratio, inclusive, or null when unverified.</param>
/// <param name="MaximumAspectRatio">The maximum width:height ratio, inclusive, or null when unverified.</param>
public sealed record FacebookImageLimits(
    IReadOnlyCollection<ImageFileFormat>? AcceptedFormats = null,
    long? MaximumBytes = null,
    int? MinimumWidth = null,
    int? MaximumWidth = null,
    AspectRatio? MinimumAspectRatio = null,
    AspectRatio? MaximumAspectRatio = null)
{
    /// <summary>Gets the limit set in which every limit is unverified.</summary>
    public static FacebookImageLimits Unverified { get; } = new();
}
