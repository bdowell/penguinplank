namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Header metadata of an image. Reading it never requires decoding the pixels.</summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="ByteSize">The encoded size in bytes.</param>
/// <param name="Format">The detected format.</param>
public sealed record ImageFacts(int Width, int Height, long ByteSize, ImageFileFormat Format);
