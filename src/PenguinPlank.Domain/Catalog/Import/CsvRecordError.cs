namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>A data record that was skipped because it is malformed. Parsing continued with later records.</summary>
/// <param name="RecordNumber">The 1-based position of the record among data records.</param>
/// <param name="LineNumber">The 1-based physical line on which the record starts.</param>
/// <param name="Code">One of the <see cref="CsvRecordErrorCodes"/> values.</param>
/// <param name="Description">A description safe to show to the Owner. It never contains a cell value.</param>
public sealed record CsvRecordError(int RecordNumber, int LineNumber, string Code, string Description);
