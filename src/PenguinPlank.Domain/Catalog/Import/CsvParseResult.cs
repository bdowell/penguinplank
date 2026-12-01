namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The outcome of parsing a CSV file that passed every file-level check.</summary>
/// <param name="Header">All header names in order, and which of them were retained.</param>
/// <param name="Records">The well-formed, non-empty records, carrying retained columns only.</param>
/// <param name="RecordErrors">The malformed records that were skipped.</param>
/// <param name="EmptyRecords">The positions of the records with only empty fields, which were skipped.</param>
public sealed record CsvParseResult(
    CsvHeader Header,
    IReadOnlyList<CsvRecord> Records,
    IReadOnlyList<CsvRecordError> RecordErrors,
    IReadOnlyList<CsvEmptyRecord> EmptyRecords)
{
    /// <summary>Gets the number of records that contained only empty fields.</summary>
    public int EmptyRecordCount => EmptyRecords.Count;
}
