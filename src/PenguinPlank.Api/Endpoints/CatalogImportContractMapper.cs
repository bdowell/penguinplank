using System.Globalization;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Contracts.CatalogImport;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Pure mapping between the catalog import transport contracts and the Application and Domain types.
/// It holds no business rule: it renames, formats enum values as stable strings, and rejects a request
/// value that is not a recognized member (requirements 7.2, 7.5, 7.6, 8.1, 9.1).
/// </summary>
public static class CatalogImportContractMapper
{
    /// <summary>The most rows a ProblemDetails <c>rows</c> extension lists.</summary>
    public const int MaxProblemRows = 200;

    /// <summary>Maps a preview summary to its response.</summary>
    /// <param name="summary">The Application summary.</param>
    /// <returns>The response, carrying the preview's concurrency token as <see cref="ImportPreviewResponse.ETag"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="summary"/> is <see langword="null"/>.</exception>
    public static ImportPreviewResponse ToResponse(ImportPreviewSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        StoredImportPreview preview = summary.Preview;
        return new ImportPreviewResponse
        {
            PreviewId = preview.PreviewId,
            FileName = preview.FileName,
            FileSha256 = preview.FileSha256,
            CreatedAtUtc = preview.CreatedAtUtc,
            ExpiresAtUtc = preview.ExpiresAtUtc,
            ConnectionId = preview.ConnectionId,
            UnitOfMeasure = preview.UnitOfMeasure,
            IncludeArchived = preview.Decisions.IncludeArchived,
            OutcomeCounts = summary.OutcomeCounts.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value),
            SeverityCounts = summary.SeverityCounts.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value),
            SkippedArchivedHandleCount = summary.SkippedArchivedHandles,
            SkippedArchivedRecordCount = summary.SkippedArchivedRecords,
            ImageOnlyRecordCount = summary.ImageOnlyRecords,
            TypeTracking = [.. summary.TypeTable.Select(row => ToResponse(row, preview.Decisions))],
            NotImportedColumns = [.. summary.NotImportedColumns],
            Decisions = ToContract(preview.Decisions),
            SelectedCreateCount = summary.SelectedCreateRows,
            SelectedUpdateCount = summary.SelectedUpdateRows,
            ProductsToCreateCount = summary.Forecast.ProductsToCreate,
            VariantsToCreateCount = summary.Forecast.VariantsToCreate,
            ProductsToUpdateCount = summary.Forecast.ProductsToUpdate,
            VariantsToUpdateCount = summary.Forecast.VariantsToUpdate,
            MappingsToCreateCount = summary.Forecast.MappingsToCreate,
            ETag = preview.ETagToken,
        };
    }

    /// <summary>Maps one plan row to its response.</summary>
    /// <param name="row">The plan row.</param>
    /// <param name="decisions">The current decisions, used for selection and the suggestion decision.</param>
    /// <returns>The row response.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static ImportPreviewRowResponse ToResponse(ImportPlanRow row, ImportDecisions decisions)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(decisions);

        return new ImportPreviewRowResponse
        {
            RecordNumber = row.RecordNumber,
            LineNumber = row.LineNumber,
            Handle = row.Handle,
            Sku = row.Sku,
            Outcome = row.Outcome.ToString(),
            ShopifyType = row.ShopifyType,
            VariantName = row.VariantName,
            MatchedProductId = row.MatchedProductId,
            MatchedVariantId = row.MatchedVariantId,
            Suggestion = row.Suggestion is null ? null : ToResponse(row.Suggestion, SuggestionDecision(row.RecordNumber, decisions)),
            Differences = [.. row.ProductDiffs.Concat(row.VariantDiffs).Select(ToResponse)],
            Messages = [.. row.Messages.Select(ToResponse)],
            IsSelected = IsSelected(row, decisions),
        };
    }

    /// <summary>Maps a page of plan rows to the paged response.</summary>
    /// <param name="page">The Application page, which carries the preview's decisions.</param>
    /// <returns>The paged response.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The page carries no decisions.</exception>
    public static PagedResponse<ImportPreviewRowResponse> ToResponse(ImportPreviewRowsPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        ImportDecisions decisions = page.Decisions
            ?? throw new ArgumentException("The page must carry the preview decisions.", nameof(page));

        return new PagedResponse<ImportPreviewRowResponse>
        {
            Items = [.. page.Items.Select(row => ToResponse(row, decisions))],
            TotalCount = page.TotalCount,
            PageNumber = page.PageNumber,
            PageSize = page.PageSize,
        };
    }

    /// <summary>Maps a stored run to its response.</summary>
    /// <param name="run">The stored run.</param>
    /// <returns>The run response.</returns>
    /// <remarks>
    /// The run stores one unchanged-row count, which counts variant rows, so it fills
    /// <see cref="ImportRunResponse.VariantsUnchanged"/>. The run does not record unchanged products, so
    /// <see cref="ImportRunResponse.ProductsUnchanged"/> is zero.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="run"/> is <see langword="null"/>.</exception>
    public static ImportRunResponse ToResponse(ImportRunRecord run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return new ImportRunResponse
        {
            RunId = run.RunId,
            PreviewId = run.PreviewId,
            ProductsCreated = run.ProductsCreated,
            ProductsUpdated = run.ProductsUpdated,
            ProductsUnchanged = 0,
            VariantsCreated = run.VariantsCreated,
            VariantsUpdated = run.VariantsUpdated,
            VariantsUnchanged = run.RowsUnchanged,
            MappingsCreated = run.MappingsCreated,
            RowsNotSelected = run.RowsNotSelected,
            AppliedAtUtc = run.AppliedAtUtc,
        };
    }

    /// <summary>Maps the decisions body to the Domain decisions.</summary>
    /// <param name="contract">The request body.</param>
    /// <returns>The Domain decisions.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="contract"/> is <see langword="null"/>.</exception>
    /// <exception cref="CatalogContractFormatException">A tracking mode is not recognized, or a type key repeats.</exception>
    public static ImportDecisions ToDecisions(ImportDecisionsContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);

        Dictionary<string, TrackingMode> tracking = new(StringComparer.Ordinal);
        foreach (TypeTrackingDecision decision in contract.TypeTracking ?? [])
        {
            if (decision is null || string.IsNullOrEmpty(decision.TypeKey))
            {
                throw new CatalogContractFormatException("Each type tracking decision requires a type key.");
            }

            if (!tracking.TryAdd(decision.TypeKey, CatalogContractMapper.ParseTrackingMode(decision.TrackingMode)))
            {
                throw new CatalogContractFormatException($"The type key '{decision.TypeKey}' appears more than once.");
            }
        }

        return new ImportDecisions(
            contract.IncludeArchived,
            tracking,
            new HashSet<int>(contract.AcceptedSuggestionRecordNumbers ?? []),
            new HashSet<int>(contract.DeclinedSuggestionRecordNumbers ?? []),
            new Dictionary<int, bool>(contract.SelectionOverrides ?? new Dictionary<int, bool>()));
    }

    /// <summary>Maps the Domain decisions to their transport form.</summary>
    /// <param name="decisions">The Domain decisions.</param>
    /// <returns>The decisions contract, with collections in a stable order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="decisions"/> is <see langword="null"/>.</exception>
    public static ImportDecisionsContract ToContract(ImportDecisions decisions)
    {
        ArgumentNullException.ThrowIfNull(decisions);

        return new ImportDecisionsContract
        {
            IncludeArchived = decisions.IncludeArchived,
            TypeTracking =
            [
                .. decisions.TypeTracking
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => new TypeTrackingDecision { TypeKey = pair.Key, TrackingMode = pair.Value.ToString() }),
            ],
            AcceptedSuggestionRecordNumbers = [.. decisions.AcceptedSuggestions.Order()],
            DeclinedSuggestionRecordNumbers = [.. decisions.DeclinedSuggestions.Order()],
            SelectionOverrides = decisions.SelectionOverrides.ToDictionary(pair => pair.Key, pair => pair.Value),
        };
    }

    /// <summary>Parses an optional row outcome filter.</summary>
    /// <param name="value">The query value, or <see langword="null"/> or blank for no filter.</param>
    /// <returns>The outcome, or <see langword="null"/> for no filter.</returns>
    /// <exception cref="CatalogContractFormatException">The value is not an outcome name.</exception>
    public static ImportRowOutcome? ParseOutcome(string? value)
    {
        return ParseOptionalEnum<ImportRowOutcome>(value, "outcome");
    }

    /// <summary>Parses an optional message severity filter.</summary>
    /// <param name="value">The query value, or <see langword="null"/> or blank for no filter.</param>
    /// <returns>The severity, or <see langword="null"/> for no filter.</returns>
    /// <exception cref="CatalogContractFormatException">The value is not a severity name.</exception>
    public static ImportSeverity? ParseSeverity(string? value)
    {
        return ParseOptionalEnum<ImportSeverity>(value, "severity");
    }

    /// <summary>Maps the rows a failure names to the ProblemDetails <c>rows</c> extension value.</summary>
    /// <param name="rows">The rows named by the failure.</param>
    /// <returns>At most <see cref="MaxProblemRows"/> entries, in the order given.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<object> ToProblemRows(IReadOnlyList<PenguinPlank.Domain.Common.BusinessErrorRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        return
        [
            .. rows.Take(MaxProblemRows).Select(row => new
            {
                recordNumber = row.RecordNumber,
                lineNumber = row.LineNumber,
                handle = row.Handle,
                sku = row.Sku,
                code = row.Code,
            }),
        ];
    }

    private static T? ParseOptionalEnum<T>(string? value, string name)
        where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (Enum.TryParse(value, ignoreCase: true, out T parsed) && Enum.IsDefined(parsed))
        {
            return parsed;
        }

        throw new CatalogContractFormatException(
            string.Create(CultureInfo.InvariantCulture, $"The '{name}' filter '{value}' is not recognized."));
    }

    // Mirrors ImportSelection.Resolve for one row: Creates default on, Updates default off, and an
    // explicit override wins. Other outcomes are never selected.
    private static bool IsSelected(ImportPlanRow row, ImportDecisions decisions)
    {
        if (row.Outcome is not (ImportRowOutcome.Create or ImportRowOutcome.Update))
        {
            return false;
        }

        return decisions.SelectionOverrides.TryGetValue(row.RecordNumber, out bool overridden)
            ? overridden
            : row.Outcome == ImportRowOutcome.Create;
    }

    private static string SuggestionDecision(int recordNumber, ImportDecisions decisions)
    {
        if (decisions.AcceptedSuggestions.Contains(recordNumber))
        {
            return "Accepted";
        }

        return decisions.DeclinedSuggestions.Contains(recordNumber) ? "Declined" : "Pending";
    }

    private static TypeTrackingRowResponse ToResponse(TypeTrackingRow row, ImportDecisions decisions)
    {
        return new TypeTrackingRowResponse
        {
            TypeKey = row.TypeKey,
            DisplayType = row.DisplayType,
            VariantCount = row.VariantCount,
            SuggestedTrackingMode = row.Suggested.ToString(),
            ConfirmedTrackingMode = decisions.TypeTracking.TryGetValue(row.TypeKey, out TrackingMode confirmed)
                ? confirmed.ToString()
                : null,
        };
    }

    private static SkuSuggestionResponse ToResponse(SkuSuggestion suggestion, string decision)
    {
        return new SkuSuggestionResponse
        {
            VariantId = suggestion.VariantId,
            ProductId = suggestion.ProductId,
            Sku = suggestion.Sku,
            Decision = decision,
        };
    }

    private static FieldDiffResponse ToResponse(FieldDiff diff)
    {
        return new FieldDiffResponse { Field = diff.Field, Before = diff.Before, After = diff.After };
    }

    private static ImportMessageResponse ToResponse(ImportMessage message)
    {
        return new ImportMessageResponse
        {
            Code = message.Code,
            Severity = message.Severity.ToString(),
            RecordNumber = message.RecordNumber,
            LineNumber = message.LineNumber,
            Column = message.Column,
            Description = message.Description,
        };
    }
}
