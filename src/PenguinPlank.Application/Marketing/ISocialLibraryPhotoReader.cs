using PenguinPlank.Application.Media;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;

namespace PenguinPlank.Application.Marketing;

/// <summary>An existing library image that may be attached to a draft.</summary>
/// <param name="MediaAssetId">The <c>MediaAsset</c> identifier.</param>
/// <param name="Caption">The asset's caption, if any.</param>
/// <param name="MimeType">The validated image MIME type (JPEG, PNG or WebP).</param>
/// <param name="SizeBytes">The size in bytes.</param>
/// <param name="Checksum">The content checksum, copied onto the draft photo row.</param>
public sealed record SocialLibraryPhoto(
    Guid MediaAssetId,
    string? Caption,
    string MimeType,
    long SizeBytes,
    string Checksum);

/// <summary>Reads library photos linked to a draft's source. Reads only; never changes a <c>MediaAsset</c>.</summary>
public interface ISocialLibraryPhotoReader
{
    /// <summary>Lists JPEG, PNG and WebP images linked to the source's event, product or variant.</summary>
    /// <param name="sourceType">The draft's source type.</param>
    /// <param name="sourceId">The draft's source id.</param>
    /// <param name="variantId">The draft's variant, if any.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result<IReadOnlyList<SocialLibraryPhoto>>> ListEligibleAsync(
        SocialSourceType sourceType,
        Guid sourceId,
        Guid? variantId,
        CancellationToken cancellationToken);

    /// <summary>Opens a library photo's bytes. The caller disposes the returned content.</summary>
    /// <param name="mediaAssetId">The <c>MediaAsset</c> identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result<MediaContent>> OpenAsync(Guid mediaAssetId, CancellationToken cancellationToken);
}
