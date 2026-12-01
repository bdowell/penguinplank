namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The position of a record whose fields are all empty. Such a record is skipped.</summary>
/// <param name="RecordNumber">The 1-based position of the record among data records.</param>
/// <param name="LineNumber">The 1-based physical line on which the record starts.</param>
public sealed record CsvEmptyRecord(int RecordNumber, int LineNumber);
