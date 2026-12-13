using PenguinPlank.Application.Media;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Marketing;

/// <summary>
/// The private store for uploaded draft photos. Files live in their own folder, under random keys, and are
/// never listed in the media library.
/// </summary>
public interface ISocialPhotoStore
{
    /// <summary>
    /// Validates the upload (image allowlist, magic bytes, size) and stores it under a random key that is never
    /// derived from the client file name. Nothing is stored when validation fails.
    /// </summary>
    /// <param name="upload">The upload.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result<StoredMedia>> SaveAsync(MediaUpload upload, CancellationToken cancellationToken);

    /// <summary>Opens a stored photo. The caller disposes the returned content.</summary>
    /// <param name="key">The storage key.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result<MediaContent>> OpenAsync(StorageKey key, CancellationToken cancellationToken);

    /// <summary>Deletes a stored photo.</summary>
    /// <param name="key">The storage key.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result> DeleteAsync(StorageKey key, CancellationToken cancellationToken);
}
