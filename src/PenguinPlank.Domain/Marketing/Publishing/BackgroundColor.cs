namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>An Owner-selected opaque background colour for padding.</summary>
/// <param name="Red">The red channel.</param>
/// <param name="Green">The green channel.</param>
/// <param name="Blue">The blue channel.</param>
public readonly record struct BackgroundColor(byte Red, byte Green, byte Blue);
