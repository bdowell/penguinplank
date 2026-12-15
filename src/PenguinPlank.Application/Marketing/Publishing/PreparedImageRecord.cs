using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// A read model of a prepared image record. The storage key and file path are private to the store and never appear here.
/// </summary>
/// <param name="Id">The prepared image id.</param>
/// <param name="Sha256">The lower-case hexadecimal SHA-256 of the stored bytes.</param>
/// <param name="MimeType">The MIME type (<c>image/jpeg</c>).</param>
/// <param name="SizeBytes">The size in bytes.</param>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="SourcePhotoId">The planner photo the image was prepared from.</param>
/// <param name="CreatedAtUtc">When the record was created.</param>
/// <param name="PurgedAtUtc">When the bytes were purged, or <see langword="null"/>. Set once.</param>
public sealed record PreparedImageRecord(
    Guid Id,
    string Sha256,
    string MimeType,
    long SizeBytes,
    int Width,
    int Height,
    Guid SourcePhotoId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? PurgedAtUtc)
{
    /// <summary>Gets a value indicating whether the bytes were purged.</summary>
    public bool IsPurged => PurgedAtUtc.HasValue;

    /// <summary>Converts to the facts <see cref="PreparedImagePurgePolicy"/> needs.</summary>
    /// <returns>The facts.</returns>
    public PreparedImageFacts ToFacts() => new(Id, PurgedAtUtc);

    /// <summary>Converts to the reference an approval content carries.</summary>
    /// <returns>The reference.</returns>
    public PreparedImageRef ToRef() => new(Id, Sha256);
}
