using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Shared rules for reading a usable preview: the actor must be an Owner, and an unknown, expired, or applied
/// preview is reported as <see cref="ErrorCode.ImportPreviewNotFound"/> (requirement 7.11).
/// </summary>
internal static class ImportPreviewAccess
{
    /// <summary>Checks that the actor may use the import endpoints.</summary>
    /// <param name="actor">The authenticated actor.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Forbidden"/> failure.</returns>
    public static Result CheckOwner(ActorContext actor)
    {
        return actor.Role == Role.Owner
            ? Result.Success()
            : Result.Failure(ErrorCode.Forbidden, "Only an Owner can import a catalog.");
    }

    /// <summary>Reads a preview header that is still active and unexpired.</summary>
    /// <param name="store">The preview store.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The header, or an <see cref="ErrorCode.ImportPreviewNotFound"/> failure.</returns>
    public static async Task<Result<StoredImportPreview>> GetUsableAsync(
        IImportPreviewStore store,
        TimeProvider timeProvider,
        Guid previewId,
        CancellationToken cancellationToken)
    {
        StoredImportPreview? preview = await store.GetAsync(previewId, cancellationToken).ConfigureAwait(false);
        if (preview is null
            || preview.Status != ImportPreviewStatus.Active
            || ImportPreviewLifetime.IsExpired(timeProvider.GetUtcNow(), preview.ExpiresAtUtc))
        {
            return NotFound<StoredImportPreview>();
        }

        return Result.Success(preview);
    }

    /// <summary>Reads a usable preview header together with its stored plan.</summary>
    /// <param name="store">The preview store.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The header and plan, or an <see cref="ErrorCode.ImportPreviewNotFound"/> failure.</returns>
    public static async Task<Result<(StoredImportPreview Preview, ImportPlan Plan)>> GetUsableWithPlanAsync(
        IImportPreviewStore store,
        TimeProvider timeProvider,
        Guid previewId,
        CancellationToken cancellationToken)
    {
        Result<StoredImportPreview> preview = await GetUsableAsync(store, timeProvider, previewId, cancellationToken)
            .ConfigureAwait(false);
        if (preview.IsFailure)
        {
            return Result.Failure<(StoredImportPreview, ImportPlan)>(preview.Error);
        }

        ImportPlan? plan = await store.GetPlanAsync(previewId, cancellationToken).ConfigureAwait(false);
        return plan is null
            ? NotFound<(StoredImportPreview, ImportPlan)>()
            : Result.Success((preview.Value, plan));
    }

    private static Result<T> NotFound<T>()
    {
        return Result.Failure<T>(ErrorCode.ImportPreviewNotFound, "The import preview was not found or has expired.");
    }
}
