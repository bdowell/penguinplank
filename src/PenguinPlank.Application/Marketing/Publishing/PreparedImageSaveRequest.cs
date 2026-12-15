namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>A request to store a prepared image after the Owner confirmed its checksum.</summary>
/// <param name="ImageId">The identifier of the new prepared image record.</param>
/// <param name="Content">The image bytes. The caller owns and disposes the stream.</param>
/// <param name="MimeType">The MIME type; only <c>image/jpeg</c> is accepted.</param>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="SourcePhotoId">The planner photo the image was prepared from.</param>
/// <param name="ExpectedSha256">The SHA-256 the Owner confirmed. The store computes the checksum of the bytes and refuses a mismatch.</param>
/// <param name="CreatedAtUtc">The creation instant.</param>
public sealed record PreparedImageSaveRequest(
    Guid ImageId,
    Stream Content,
    string MimeType,
    int Width,
    int Height,
    Guid SourcePhotoId,
    string ExpectedSha256,
    DateTimeOffset CreatedAtUtc);
