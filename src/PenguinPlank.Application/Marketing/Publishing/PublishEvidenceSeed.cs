using System.Globalization;
using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The image facts recorded as publishing evidence when an approval is created, before anything is published. They
/// are copied values: there is no reference to the prepared image record, so purging the image cannot change them.
/// </summary>
public sealed record PublishEvidenceSeed
{
    private const int Sha256HexLength = 64;

    /// <summary>Creates the seed.</summary>
    /// <param name="imageSha256">The image SHA-256 as 64 hexadecimal characters.</param>
    /// <param name="imageWidth">The width in pixels; positive.</param>
    /// <param name="imageHeight">The height in pixels; positive.</param>
    /// <param name="imageSizeBytes">The size in bytes; positive.</param>
    /// <param name="mimeType">The MIME type; only <c>image/jpeg</c> is allowed in the MVP.</param>
    /// <exception cref="ArgumentException">A value is out of range or the MIME type is not allowed.</exception>
    public PublishEvidenceSeed(string imageSha256, int imageWidth, int imageHeight, long imageSizeBytes, string mimeType)
    {
        ArgumentNullException.ThrowIfNull(imageSha256);
        if (imageSha256.Length != Sha256HexLength || !imageSha256.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("The checksum must be 64 hexadecimal characters.", nameof(imageSha256));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(imageWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(imageHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(imageSizeBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(mimeType);
        if (!string.Equals(mimeType, PublishEvidence.JpegMimeType, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Only image/jpeg can be recorded as publish evidence.", nameof(mimeType));
        }

        ImageSha256 = imageSha256.ToLower(CultureInfo.InvariantCulture);
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
        ImageSizeBytes = imageSizeBytes;
        MimeType = PublishEvidence.JpegMimeType;
    }

    /// <summary>Gets the lower-case hexadecimal SHA-256 of the image.</summary>
    public string ImageSha256 { get; }

    /// <summary>Gets the width in pixels.</summary>
    public int ImageWidth { get; }

    /// <summary>Gets the height in pixels.</summary>
    public int ImageHeight { get; }

    /// <summary>Gets the size in bytes.</summary>
    public long ImageSizeBytes { get; }

    /// <summary>Gets the MIME type.</summary>
    public string MimeType { get; }
}
