using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Returns the review summary of a stored preview: header, Type_Tracking_Table, decisions, and counts
/// (requirements 7.2, 7.3, 7.11). An unknown or expired preview is reported as
/// <see cref="ErrorCode.ImportPreviewNotFound"/>.
/// </summary>
public sealed class GetImportPreviewUseCase
{
    private readonly IImportPreviewStore _previewStore;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="previewStore">Reads the stored preview.</param>
    /// <param name="timeProvider">The clock used for the expiry check.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public GetImportPreviewUseCase(IImportPreviewStore previewStore, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(previewStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _previewStore = previewStore;
        _timeProvider = timeProvider;
    }

    /// <summary>Reads the summary of a preview.</summary>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The summary, or a failure: <see cref="ErrorCode.Forbidden"/> or <see cref="ErrorCode.ImportPreviewNotFound"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="actor"/> is <see langword="null"/>.</exception>
    public async Task<Result<ImportPreviewSummary>> ExecuteAsync(
        Guid previewId,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        cancellationToken.ThrowIfCancellationRequested();

        Result owner = ImportPreviewAccess.CheckOwner(actor);
        if (owner.IsFailure)
        {
            return Result.Failure<ImportPreviewSummary>(owner.Error);
        }

        Result<(StoredImportPreview Preview, ImportPlan Plan)> loaded = await ImportPreviewAccess
            .GetUsableWithPlanAsync(_previewStore, _timeProvider, previewId, cancellationToken)
            .ConfigureAwait(false);
        return loaded.IsFailure
            ? Result.Failure<ImportPreviewSummary>(loaded.Error)
            : Result.Success(ImportPreviewSummary.From(loaded.Value.Preview, loaded.Value.Plan));
    }
}
