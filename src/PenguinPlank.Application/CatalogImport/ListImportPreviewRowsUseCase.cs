using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>The filter and paging inputs of a row listing.</summary>
/// <param name="PreviewId">The preview identifier.</param>
/// <param name="Outcome">Keeps only rows with this outcome; <see langword="null"/> keeps all.</param>
/// <param name="Severity">Keeps only rows with at least one message of this severity; <see langword="null"/> keeps all.</param>
/// <param name="PageNumber">The one-based page number; a lower value is raised to 1.</param>
/// <param name="PageSize">The page size; null or below 1 gives 50, and above 200 gives 200.</param>
public sealed record ListImportPreviewRowsRequest(
    Guid PreviewId,
    ImportRowOutcome? Outcome,
    ImportSeverity? Severity,
    int PageNumber,
    int? PageSize);

/// <summary>One page of preview rows, in file order.</summary>
/// <param name="Items">The rows on the page.</param>
/// <param name="TotalCount">The number of rows that match the filter, over all pages.</param>
/// <param name="PageNumber">The page number applied.</param>
/// <param name="PageSize">The page size applied.</param>
public sealed record ImportPreviewRowsPage(
    IReadOnlyList<ImportPlanRow> Items,
    int TotalCount,
    int PageNumber,
    int PageSize)
{
    /// <summary>The current decisions of the preview, which decide row selection and suggestion state.</summary>
    public ImportDecisions? Decisions { get; init; }
}

/// <summary>
/// Returns filtered, paged rows from the stored plan in file order (requirements 7.6, 7.7). An unknown or
/// expired preview is reported as <see cref="ErrorCode.ImportPreviewNotFound"/>.
/// </summary>
public sealed class ListImportPreviewRowsUseCase
{
    private readonly IImportPreviewStore _previewStore;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="previewStore">Reads the stored plan.</param>
    /// <param name="timeProvider">The clock used for the expiry check.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public ListImportPreviewRowsUseCase(IImportPreviewStore previewStore, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(previewStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _previewStore = previewStore;
        _timeProvider = timeProvider;
    }

    /// <summary>Lists one page of rows.</summary>
    /// <param name="request">The filter and paging inputs.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The page, or a failure: <see cref="ErrorCode.Forbidden"/> or <see cref="ErrorCode.ImportPreviewNotFound"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<ImportPreviewRowsPage>> ExecuteAsync(
        ListImportPreviewRowsRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        cancellationToken.ThrowIfCancellationRequested();

        Result owner = ImportPreviewAccess.CheckOwner(actor);
        if (owner.IsFailure)
        {
            return Result.Failure<ImportPreviewRowsPage>(owner.Error);
        }

        Result<(StoredImportPreview Preview, ImportPlan Plan)> loaded = await ImportPreviewAccess
            .GetUsableWithPlanAsync(_previewStore, _timeProvider, request.PreviewId, cancellationToken)
            .ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<ImportPreviewRowsPage>(loaded.Error);
        }

        return Result.Success(SelectPage(loaded.Value.Plan.Rows, request) with { Decisions = loaded.Value.Preview.Decisions });
    }

    /// <summary>Filters rows and takes the requested page. A pure function of its inputs.</summary>
    /// <param name="rows">The plan rows in file order.</param>
    /// <param name="request">The filter and paging inputs.</param>
    /// <returns>The page.</returns>
    public static ImportPreviewRowsPage SelectPage(IReadOnlyList<ImportPlanRow> rows, ListImportPreviewRowsRequest request)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(request);

        PageRequest paging = new PageRequest(request.PageNumber, request.PageSize).Normalize();
        List<ImportPlanRow> matching = rows
            .Where(row => request.Outcome is null || row.Outcome == request.Outcome)
            .Where(row => request.Severity is null || row.Messages.Any(message => message.Severity == request.Severity))
            .ToList();
        List<ImportPlanRow> items = matching.Skip(paging.Skip).Take(paging.Take).ToList();
        return new ImportPreviewRowsPage(items, matching.Count, paging.EffectivePageNumber, paging.EffectivePageSize);
    }
}
