using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// The review summary of a stored preview: its header, the Type_Tracking_Table, and the counts of the current
/// plan, without the plan rows (requirements 7.2, 7.3, 7.8).
/// </summary>
/// <param name="Preview">The preview header, including the current decisions and the <c>ETag</c> token.</param>
/// <param name="TypeTable">The tracking table built from the Create rows.</param>
/// <param name="OutcomeCounts">The row count per outcome in the current plan.</param>
/// <param name="SeverityCounts">The message count per severity in the current plan.</param>
/// <param name="SkippedArchivedHandles">The number of Handles skipped as archived.</param>
/// <param name="SkippedArchivedRecords">The number of records skipped as archived.</param>
/// <param name="ImageOnlyRecords">The number of image-only records.</param>
/// <param name="NotImportedColumns">The header names that are not imported.</param>
public sealed record ImportPreviewSummary(
    StoredImportPreview Preview,
    IReadOnlyList<TypeTrackingRow> TypeTable,
    IReadOnlyDictionary<ImportRowOutcome, int> OutcomeCounts,
    IReadOnlyDictionary<ImportSeverity, int> SeverityCounts,
    int SkippedArchivedHandles,
    int SkippedArchivedRecords,
    int ImageOnlyRecords,
    IReadOnlyList<string> NotImportedColumns)
{
    /// <summary>The number of Create rows selected under the current decisions.</summary>
    public int SelectedCreateRows { get; init; }

    /// <summary>The number of Update rows selected under the current decisions.</summary>
    public int SelectedUpdateRows { get; init; }

    /// <summary>The products, variants, and mappings an apply would create or update under the current decisions.</summary>
    public ImportApplyForecast Forecast { get; init; } = new(0, 0, 0, 0, 0);

    /// <summary>Builds the summary of a header and its plan.</summary>
    /// <param name="preview">The preview header.</param>
    /// <param name="plan">The current plan.</param>
    /// <returns>The summary.</returns>
    public static ImportPreviewSummary From(StoredImportPreview preview, ImportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(plan);
        IReadOnlySet<int> selected = ImportSelection.Resolve(plan, preview.Decisions);
        int selectedCreates = plan.Rows.Count(row => row.Outcome == ImportRowOutcome.Create && selected.Contains(row.RecordNumber));
        int selectedUpdates = plan.Rows.Count(row => row.Outcome == ImportRowOutcome.Update && selected.Contains(row.RecordNumber));
        return new ImportPreviewSummary(
            preview,
            plan.TypeTable,
            plan.OutcomeCounts,
            plan.SeverityCounts,
            plan.SkippedArchivedHandles,
            plan.SkippedArchivedRecords,
            plan.ImageOnlyRecords,
            plan.NotImportedColumns)
        {
            SelectedCreateRows = selectedCreates,
            SelectedUpdateRows = selectedUpdates,
            Forecast = ImportApplyForecast.Calculate(plan, preview.Decisions),
        };
    }
}
