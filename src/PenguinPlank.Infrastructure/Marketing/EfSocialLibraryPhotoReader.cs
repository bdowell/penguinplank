using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Application.Media;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing;

/// <summary>
/// Lists and opens existing library images (JPEG, PNG, WebP) linked to a draft's source. It reads
/// <c>MediaAsset</c>, <c>EventMedia</c>, <c>ProductMedia</c> and <c>VariantMedia</c> and never changes them.
/// </summary>
/// <remarks>
/// Visibility is not checked here: draft routes are Owner-only and the service enforces that. A source that no longer
/// exists has no eligible photos, so the list is empty rather than an error.
/// </remarks>
public sealed class EfSocialLibraryPhotoReader : ISocialLibraryPhotoReader
{
    private static readonly string[] s_imageTypes = ["image/jpeg", "image/png", "image/webp"];

    private readonly PenguinPlankDbContext _db;
    private readonly IFileStore _fileStore;

    /// <summary>Initializes the reader.</summary>
    /// <param name="db">The context.</param>
    /// <param name="fileStore">The media file store the library bytes are opened through.</param>
    public EfSocialLibraryPhotoReader(PenguinPlankDbContext db, IFileStore fileStore)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(fileStore);
        _db = db;
        _fileStore = fileStore;
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<SocialLibraryPhoto>>> ListEligibleAsync(
        SocialSourceType sourceType,
        Guid sourceId,
        Guid? variantId,
        CancellationToken cancellationToken)
    {
        List<LinkedPhoto> linked = [];
        switch (sourceType)
        {
            case SocialSourceType.Event:
                linked.AddRange(await ReadEventPhotosAsync(sourceId, cancellationToken).ConfigureAwait(false));
                break;
            case SocialSourceType.Product:
                Result<IReadOnlyList<LinkedPhoto>> productPhotos =
                    await ReadProductOwnedPhotosAsync(sourceId, variantId, cancellationToken).ConfigureAwait(false);
                if (productPhotos.IsFailure)
                {
                    return Result.Failure<IReadOnlyList<SocialLibraryPhoto>>(productPhotos.Error);
                }

                linked.AddRange(productPhotos.Value);
                break;
            case SocialSourceType.Variant:
                linked.AddRange(await ReadVariantOwnedPhotosAsync(sourceId, cancellationToken).ConfigureAwait(false));
                break;
            case SocialSourceType.Batch:
                Guid? batchVariantId = await _db.ProductionBatches
                    .AsNoTracking()
                    .Where(batch => batch.Id == sourceId)
                    .Select(batch => (Guid?)batch.VariantId)
                    .SingleOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (batchVariantId is { } id)
                {
                    linked.AddRange(await ReadVariantOwnedPhotosAsync(id, cancellationToken).ConfigureAwait(false));
                }

                break;
            default:
                return Result.Failure<IReadOnlyList<SocialLibraryPhoto>>(ErrorCode.Validation, "The source type is not supported.");
        }

        IReadOnlyList<SocialLibraryPhoto> photos =
        [
            .. linked
                .OrderBy(photo => photo.SortOrder)
                .ThenBy(photo => photo.CreatedAtUtc)
                .ThenBy(photo => photo.Photo.MediaAssetId)
                .DistinctBy(photo => photo.Photo.MediaAssetId)
                .Select(photo => photo.Photo),
        ];
        return Result.Success(photos);
    }

    /// <inheritdoc />
    public async Task<Result<MediaContent>> OpenAsync(Guid mediaAssetId, CancellationToken cancellationToken)
    {
        AssetRow? asset = await _db.MediaAssets
            .AsNoTracking()
            .Where(item => item.Id == mediaAssetId)
            .Select(item => new AssetRow(item.StorageKey, item.MimeType))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (asset is null || !IsImageType(asset.MimeType))
        {
            return Result.Failure<MediaContent>(ErrorCode.NotFound, "The library photo was not found.");
        }

        Result<MediaContent> opened = await _fileStore
            .OpenAsync(new StorageKey(asset.StorageKey), cancellationToken)
            .ConfigureAwait(false);
        if (opened.IsFailure)
        {
            return Result.Failure<MediaContent>(ErrorCode.NotFound, "The library photo file was not found.");
        }

        // The file store reports a generic type; the asset row holds the validated one.
        MediaContent file = opened.Value;
        return Result.Success(new MediaContent(file.Stream, asset.MimeType.Trim(), file.SizeBytes));
    }

    private static bool IsImageType(string? mimeType) =>
        mimeType is not null && s_imageTypes.Contains(mimeType.Trim(), StringComparer.OrdinalIgnoreCase);

    private async Task<List<LinkedPhoto>> ReadEventPhotosAsync(Guid eventId, CancellationToken cancellationToken)
    {
        List<LinkedPhoto> rows = await (
            from link in _db.EventMedia.AsNoTracking()
            join asset in _db.MediaAssets.AsNoTracking() on link.MediaAssetId equals asset.Id
            where link.EventId == eventId && s_imageTypes.Contains(asset.MimeType)
            select new LinkedPhoto(
                link.SortOrder,
                asset.CreatedAtUtc,
                new SocialLibraryPhoto(asset.Id, asset.Caption, asset.MimeType, asset.SizeBytes, asset.Checksum)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Where(row => IsImageType(row.Photo.MimeType))];
    }

    private async Task<Result<IReadOnlyList<LinkedPhoto>>> ReadProductOwnedPhotosAsync(
        Guid productId,
        Guid? variantId,
        CancellationToken cancellationToken)
    {
        if (variantId is { } chosen
            && !await _db.ProductVariants
                .AsNoTracking()
                .AnyAsync(variant => variant.Id == chosen && variant.ProductId == productId, cancellationToken)
                .ConfigureAwait(false))
        {
            return Result.Failure<IReadOnlyList<LinkedPhoto>>(ErrorCode.Validation, "The variant does not belong to this product.");
        }

        List<LinkedPhoto> photos = await ReadProductPhotosAsync(productId, cancellationToken).ConfigureAwait(false);
        if (variantId is { } id)
        {
            photos.AddRange(await ReadVariantPhotosAsync(id, cancellationToken).ConfigureAwait(false));
        }

        return Result.Success<IReadOnlyList<LinkedPhoto>>(photos);
    }

    private async Task<List<LinkedPhoto>> ReadVariantOwnedPhotosAsync(Guid variantId, CancellationToken cancellationToken)
    {
        Guid? productId = await _db.ProductVariants
            .AsNoTracking()
            .Where(variant => variant.Id == variantId)
            .Select(variant => (Guid?)variant.ProductId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (productId is not { } owner)
        {
            return [];
        }

        List<LinkedPhoto> photos = await ReadProductPhotosAsync(owner, cancellationToken).ConfigureAwait(false);
        photos.AddRange(await ReadVariantPhotosAsync(variantId, cancellationToken).ConfigureAwait(false));
        return photos;
    }

    private async Task<List<LinkedPhoto>> ReadProductPhotosAsync(Guid productId, CancellationToken cancellationToken)
    {
        List<LinkedPhoto> rows = await (
            from link in _db.ProductMedia.AsNoTracking()
            join asset in _db.MediaAssets.AsNoTracking() on link.MediaAssetId equals asset.Id
            where link.OwnerId == productId && s_imageTypes.Contains(asset.MimeType)
            select new LinkedPhoto(
                link.SortOrder,
                asset.CreatedAtUtc,
                new SocialLibraryPhoto(asset.Id, asset.Caption, asset.MimeType, asset.SizeBytes, asset.Checksum)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Where(row => IsImageType(row.Photo.MimeType))];
    }

    private async Task<List<LinkedPhoto>> ReadVariantPhotosAsync(Guid variantId, CancellationToken cancellationToken)
    {
        List<LinkedPhoto> rows = await (
            from link in _db.VariantMedia.AsNoTracking()
            join asset in _db.MediaAssets.AsNoTracking() on link.MediaAssetId equals asset.Id
            where link.OwnerId == variantId && s_imageTypes.Contains(asset.MimeType)
            select new LinkedPhoto(
                link.SortOrder,
                asset.CreatedAtUtc,
                new SocialLibraryPhoto(asset.Id, asset.Caption, asset.MimeType, asset.SizeBytes, asset.Checksum)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Where(row => IsImageType(row.Photo.MimeType))];
    }

    private sealed record LinkedPhoto(int SortOrder, DateTimeOffset CreatedAtUtc, SocialLibraryPhoto Photo);

    private sealed record AssetRow(string StorageKey, string MimeType);
}
