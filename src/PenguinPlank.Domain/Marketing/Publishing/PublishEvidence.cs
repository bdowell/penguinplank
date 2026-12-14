using System.Globalization;

namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Immutable proof of what was published. It stores the image checksum, MIME type and dimensions as values and has no reference to
/// the prepared-image record, so it survives the purge of the image bytes.
/// </summary>
/// <remarks>
/// The container id and the post URL are deliberately not part of the evidence. They are retained durably on the publish attempt
/// rows (<c>RemoteContainerId</c> and <c>RemotePostId</c>).
/// </remarks>
public sealed record PublishEvidence
{
    /// <summary>The only image MIME type the MVP records. Other formats cannot be published, so they cannot be recorded.</summary>
    public const string JpegMimeType = "image/jpeg";

    private const int Sha256HexLength = 64;

    /// <summary>Creates the evidence.</summary>
    /// <param name="approvalId">The approval that authorized the publication. Must not be empty.</param>
    /// <param name="platform">The platform published to.</param>
    /// <param name="remotePublicationId">The identifier the platform returned for the publication. Must not be blank.</param>
    /// <param name="imageSha256">The SHA-256 of the published image as 64 hexadecimal characters. Stored in lower case.</param>
    /// <param name="imageWidth">The image width in pixels. Must be positive.</param>
    /// <param name="imageHeight">The image height in pixels. Must be positive.</param>
    /// <param name="imageSizeBytes">The image size in bytes. Must be positive.</param>
    /// <param name="mimeType">The image MIME type. For the MVP only <c>image/jpeg</c> is accepted, compared case-insensitively and stored in lower case.</param>
    /// <param name="approvedContentHash">The hash of the approved content as 64 hexadecimal characters. Stored in lower case.</param>
    /// <param name="publishedAtUtc">When the publication happened. Must have a zero offset.</param>
    /// <exception cref="ArgumentException">A value is empty, blank, malformed or not UTC, or the MIME type is not image/jpeg.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The platform is undefined or a dimension or size is not positive.</exception>
    public PublishEvidence(
        Guid approvalId,
        PublishingPlatform platform,
        string remotePublicationId,
        string imageSha256,
        int imageWidth,
        int imageHeight,
        long imageSizeBytes,
        string mimeType,
        string approvedContentHash,
        DateTimeOffset publishedAtUtc)
    {
        if (approvalId == Guid.Empty)
        {
            throw new ArgumentException("The approval identifier must not be empty.", nameof(approvalId));
        }

        if (!Enum.IsDefined(platform))
        {
            throw new ArgumentOutOfRangeException(nameof(platform), platform, "The platform is not defined.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(remotePublicationId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(imageWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(imageHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(imageSizeBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(mimeType);
        if (!string.Equals(mimeType, JpegMimeType, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Only image/jpeg can be recorded as publish evidence.", nameof(mimeType));
        }

        if (publishedAtUtc.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("The published time must be UTC.", nameof(publishedAtUtc));
        }

        ApprovalId = approvalId;
        Platform = platform;
        RemotePublicationId = remotePublicationId;
        ImageSha256 = NormalizeHash(imageSha256, nameof(imageSha256));
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
        ImageSizeBytes = imageSizeBytes;
        MimeType = JpegMimeType;
        ApprovedContentHash = NormalizeHash(approvedContentHash, nameof(approvedContentHash));
        PublishedAtUtc = publishedAtUtc;
    }

    /// <summary>Gets the approval that authorized the publication.</summary>
    public Guid ApprovalId { get; }

    /// <summary>Gets the platform published to.</summary>
    public PublishingPlatform Platform { get; }

    /// <summary>Gets the identifier the platform returned for the publication.</summary>
    public string RemotePublicationId { get; }

    /// <summary>Gets the lower-case hexadecimal SHA-256 of the published image.</summary>
    public string ImageSha256 { get; }

    /// <summary>Gets the image width in pixels.</summary>
    public int ImageWidth { get; }

    /// <summary>Gets the image height in pixels.</summary>
    public int ImageHeight { get; }

    /// <summary>Gets the image size in bytes.</summary>
    public long ImageSizeBytes { get; }

    /// <summary>Gets the image MIME type in lower case. For the MVP this is always <c>image/jpeg</c>.</summary>
    public string MimeType { get; }

    /// <summary>Gets the lower-case hexadecimal hash of the approved content.</summary>
    public string ApprovedContentHash { get; }

    /// <summary>Gets when the publication happened, in UTC.</summary>
    public DateTimeOffset PublishedAtUtc { get; }

    private static string NormalizeHash(string value, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(value, parameterName);
        if (value.Length != Sha256HexLength || !value.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("The hash must be 64 hexadecimal characters.", parameterName);
        }

        return value.ToLower(CultureInfo.InvariantCulture);
    }
}
