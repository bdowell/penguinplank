using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The private store for prepared images: bytes in a dedicated folder under random keys, plus the image record. It
/// never serves or modifies an original planner photograph. Expected failures are <see cref="Result"/> values.
/// </summary>
public interface IPreparedImageStore
{
    /// <summary>
    /// Stores the bytes under a random key and creates the record. The store computes the SHA-256 of the bytes and
    /// refuses the save with <see cref="ErrorCode.Validation"/> when it differs from the Owner-confirmed checksum or the
    /// type is not <c>image/jpeg</c>. Nothing is stored on failure.
    /// </summary>
    /// <param name="request">The save request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new record, or a failure.</returns>
    Task<Result<PreparedImageRecord>> SaveAsync(PreparedImageSaveRequest request, CancellationToken cancellationToken);

    /// <summary>Reads an image record.</summary>
    /// <param name="imageId">The image id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The record, or <see langword="null"/>.</returns>
    Task<PreparedImageRecord?> GetAsync(Guid imageId, CancellationToken cancellationToken);

    /// <summary>Opens the stored bytes. The caller disposes the handle.</summary>
    /// <param name="imageId">The image id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The handle, or <see cref="ErrorCode.NotFound"/> for an unknown or purged image.</returns>
    Task<Result<PreparedImageHandle>> OpenReadAsync(Guid imageId, CancellationToken cancellationToken);

    /// <summary>
    /// Computes the SHA-256 of the bytes as they are stored now, so the Publisher can compare it with the approved
    /// checksum immediately before a content-creating call.
    /// </summary>
    /// <param name="imageId">The image id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The lower-case hexadecimal checksum, or <see cref="ErrorCode.NotFound"/> for an unknown or purged image.</returns>
    Task<Result<string>> ComputeSha256Async(Guid imageId, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the stored bytes only. It does not touch the record's purged state (see
    /// <see cref="IPreparedImagePurgeStore"/>). Deleting bytes that are already gone succeeds.
    /// </summary>
    /// <param name="imageId">The image id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a failure when the bytes could not be deleted.</returns>
    Task<Result> DeleteContentAsync(Guid imageId, CancellationToken cancellationToken);
}
