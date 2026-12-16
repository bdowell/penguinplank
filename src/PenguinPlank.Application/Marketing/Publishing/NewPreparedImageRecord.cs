using System.Globalization;
using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The facts of a prepared image whose bytes the file store has already written.</summary>
public sealed record NewPreparedImageRecord
{
    /// <summary>The longest storage key the column holds.</summary>
    public const int MaximumStorageKeyLength = 200;

    private const int Sha256HexLength = 64;

    /// <summary>Initializes the record and validates every fact the table constrains.</summary>
    /// <param name="imageId">The image id.</param>
    /// <param name="storageKey">The random file-store key. Not shown to callers outside the file store.</param>
    /// <param name="sha256">The lower-case or upper-case hexadecimal SHA-256 of the bytes.</param>
    /// <param name="mimeType">Must be image/jpeg.</param>
    /// <param name="sizeBytes">The byte count; above zero.</param>
    /// <param name="width">The pixel width; above zero.</param>
    /// <param name="height">The pixel height; above zero.</param>
    /// <param name="sourcePhotoId">The planner photo the image was prepared from.</param>
    /// <param name="createdAtUtc">When the image was prepared.</param>
    public NewPreparedImageRecord(
        Guid imageId,
        string storageKey,
        string sha256,
        string mimeType,
        long sizeBytes,
        int width,
        int height,
        Guid sourcePhotoId,
        DateTimeOffset createdAtUtc)
    {
        if (imageId == Guid.Empty)
        {
            throw new ArgumentException("The image id must not be empty.", nameof(imageId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        if (storageKey.Length > MaximumStorageKeyLength)
        {
            throw new ArgumentException("The storage key is too long.", nameof(storageKey));
        }

        ArgumentNullException.ThrowIfNull(sha256);
        if (sha256.Length != Sha256HexLength || !sha256.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("The checksum must be 64 hexadecimal characters.", nameof(sha256));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(mimeType);
        if (!string.Equals(mimeType, PublishEvidence.JpegMimeType, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Only image/jpeg can be stored.", nameof(mimeType));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ImageId = imageId;
        StorageKey = storageKey;
        Sha256 = sha256.ToLower(CultureInfo.InvariantCulture);
        MimeType = PublishEvidence.JpegMimeType;
        SizeBytes = sizeBytes;
        Width = width;
        Height = height;
        SourcePhotoId = sourcePhotoId;
        CreatedAtUtc = createdAtUtc.ToUniversalTime();
    }

    /// <summary>Gets the image id.</summary>
    public Guid ImageId { get; }

    /// <summary>Gets the file-store key.</summary>
    public string StorageKey { get; }

    /// <summary>Gets the lower-case SHA-256 of the bytes.</summary>
    public string Sha256 { get; }

    /// <summary>Gets the MIME type (image/jpeg).</summary>
    public string MimeType { get; }

    /// <summary>Gets the byte count.</summary>
    public long SizeBytes { get; }

    /// <summary>Gets the pixel width.</summary>
    public int Width { get; }

    /// <summary>Gets the pixel height.</summary>
    public int Height { get; }

    /// <summary>Gets the source planner photo id.</summary>
    public Guid SourcePhotoId { get; }

    /// <summary>Gets the creation time.</summary>
    public DateTimeOffset CreatedAtUtc { get; }
}
