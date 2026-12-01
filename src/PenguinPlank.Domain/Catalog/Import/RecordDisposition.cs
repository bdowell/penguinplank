namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The classification of one file record and every message about it.</summary>
/// <param name="RecordNumber">The Record_Number.</param>
/// <param name="LineNumber">The Line_Number.</param>
/// <param name="Kind">How the record was classified.</param>
/// <param name="Handle">The trimmed Handle, or absent (always absent for parse errors and empty records).</param>
/// <param name="Sku">The normalized SKU of a variant record, or absent.</param>
/// <param name="Messages">Every message about the record, in the order they were produced.</param>
public sealed record RecordDisposition(
    int RecordNumber,
    int LineNumber,
    RecordDispositionKind Kind,
    string? Handle,
    string? Sku,
    IReadOnlyList<ImportMessage> Messages);
