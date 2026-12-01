namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The computed result of planning one import preview.</summary>
/// <param name="Rows">One row per file record, in file order.</param>
/// <param name="TypeTable">The tracking table built from Create rows.</param>
/// <param name="OutcomeCounts">The row count per outcome.</param>
/// <param name="SeverityCounts">The message count per severity.</param>
/// <param name="SkippedArchivedHandles">The number of Handles skipped as archived.</param>
/// <param name="SkippedArchivedRecords">The number of records skipped as archived.</param>
/// <param name="ImageOnlyRecords">The number of image-only records.</param>
/// <param name="NotImportedColumns">The header names that were not imported.</param>
public sealed record ImportPlan(
    IReadOnlyList<ImportPlanRow> Rows,
    IReadOnlyList<TypeTrackingRow> TypeTable,
    IReadOnlyDictionary<ImportRowOutcome, int> OutcomeCounts,
    IReadOnlyDictionary<ImportSeverity, int> SeverityCounts,
    int SkippedArchivedHandles,
    int SkippedArchivedRecords,
    int ImageOnlyRecords,
    IReadOnlyList<string> NotImportedColumns);
