namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>One accepted data record.</summary>
/// <param name="RecordNumber">The 1-based position of the record among data records, excluding the header.</param>
/// <param name="LineNumber">The 1-based physical line on which the record starts.</param>
/// <param name="Values">The cell values aligned to the retained columns only. An empty cell is an empty string.</param>
public sealed record CsvRecord(int RecordNumber, int LineNumber, IReadOnlyList<string?> Values);
