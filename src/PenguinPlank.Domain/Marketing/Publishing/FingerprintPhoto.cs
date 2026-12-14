namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>A chosen photo as the approval depends on it.</summary>
/// <param name="PhotoId">The photo identifier (library asset id or upload key).</param>
/// <param name="Checksum">The photo content checksum.</param>
public sealed record FingerprintPhoto(string PhotoId, string Checksum);
