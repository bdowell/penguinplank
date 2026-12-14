namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// A geometric plan for producing the publication image: take <see cref="SourceRegion"/> from the source, place it on a
/// canvas of <see cref="CanvasWidth"/> x <see cref="CanvasHeight"/> at the offset (filled with the background), then scale
/// the canvas aspect-preservingly to <see cref="OutputWidth"/> x <see cref="OutputHeight"/> and encode as JPEG.
/// </summary>
/// <param name="Kind">Crop or Pad.</param>
/// <param name="SourceRegion">The source rectangle used.</param>
/// <param name="CanvasWidth">The canvas width before scaling.</param>
/// <param name="CanvasHeight">The canvas height before scaling.</param>
/// <param name="OffsetX">The left offset of the source region on the canvas.</param>
/// <param name="OffsetY">The top offset of the source region on the canvas.</param>
/// <param name="Background">The padding colour, or null for a crop.</param>
/// <param name="OutputWidth">The output width after scaling.</param>
/// <param name="OutputHeight">The output height after scaling.</param>
public sealed record TransformPlan(
    ImageRemediationKind Kind,
    CropBox SourceRegion,
    int CanvasWidth,
    int CanvasHeight,
    int OffsetX,
    int OffsetY,
    BackgroundColor? Background,
    int OutputWidth,
    int OutputHeight)
{
    /// <summary>
    /// Gets a value indicating that the Owner must confirm the final preview before anything is stored. Always true.
    /// The encoded size is not known here and must be verified by the caller after encoding.
    /// </summary>
    public bool RequiresOwnerConfirmation { get; } = true;
}
