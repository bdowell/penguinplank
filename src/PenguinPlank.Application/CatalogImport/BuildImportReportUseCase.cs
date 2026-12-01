using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Builds the error report CSV of a stored preview. Every field is written with formula neutralization on, so
/// a spreadsheet never evaluates text copied from the uploaded file (requirements 5.3, 5.6, 5.7).
/// </summary>
public sealed class BuildImportReportUseCase
{
    private readonly IImportPreviewStore _previewStore;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="previewStore">Reads the stored plan.</param>
    /// <param name="timeProvider">The clock used for the expiry check.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public BuildImportReportUseCase(IImportPreviewStore previewStore, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(previewStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _previewStore = previewStore;
        _timeProvider = timeProvider;
    }

    /// <summary>Builds the report text.</summary>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The CSV text, or a failure: <see cref="ErrorCode.Forbidden"/> or <see cref="ErrorCode.ImportPreviewNotFound"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="actor"/> is <see langword="null"/>.</exception>
    public async Task<Result<string>> ExecuteAsync(Guid previewId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        cancellationToken.ThrowIfCancellationRequested();

        Result owner = ImportPreviewAccess.CheckOwner(actor);
        if (owner.IsFailure)
        {
            return Result.Failure<string>(owner.Error);
        }

        Result<(StoredImportPreview Preview, ImportPlan Plan)> loaded = await ImportPreviewAccess
            .GetUsableWithPlanAsync(_previewStore, _timeProvider, previewId, cancellationToken)
            .ConfigureAwait(false);
        return loaded.IsFailure
            ? Result.Failure<string>(loaded.Error)
            : Result.Success(CsvWriter.Format(ImportReportBuilder.Build(loaded.Value.Plan), neutralizeFormulas: true));
    }
}
