namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>A header and data records ready to be written as CSV text.</summary>
/// <param name="Header">The header texts in column order.</param>
/// <param name="Records">The data records. Each record has one value per header column.</param>
public sealed record CsvTable(IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Records);
