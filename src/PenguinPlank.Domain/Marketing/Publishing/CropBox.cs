namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>An Owner-supplied crop rectangle in source pixels.</summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct CropBox(int X, int Y, int Width, int Height);
