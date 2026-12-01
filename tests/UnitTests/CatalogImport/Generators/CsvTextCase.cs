using PenguinPlank.Domain.Catalog.Import;

namespace UnitTests.CatalogImport.Generators;

/// <summary>Generated CSV text together with the table it was written from.</summary>
/// <param name="Table">The header and records.</param>
/// <param name="Text">The text produced by <see cref="CsvWriter"/> without formula neutralization.</param>
public sealed record CsvTextCase(CsvTable Table, string Text);
