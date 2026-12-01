using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace UnitTests.CatalogImport.Generators;

/// <summary>CsCheck generators for CSV text with quotes, commas, CR, LF, tabs, formula starters, and Unicode.</summary>
public static class CsvTextGenerators
{
    /// <summary>The characters of a generated cell. Includes every character that forces quoting.</summary>
    public const string CellAlphabet = "aZ1 ,\"\r\n\t=+-@'\u00E9\u00DF\u4E2D";

    private const int MinimumColumns = 3;
    private const int MaximumColumns = 6;
    private const int MaximumRecords = 6;
    private const int MaximumCellLength = 8;

    private static readonly string[] s_requiredColumns = [.. ShopifyColumns.RequiredColumns];

    private static readonly Gen<string> s_genCell = Gen.String[Gen.Char[CellAlphabet], 0, MaximumCellLength];

    /// <summary>Gets a generator of a single cell value, possibly empty.</summary>
    /// <returns>The generator.</returns>
    public static Gen<string> Cell()
    {
        return s_genCell;
    }

    /// <summary>
    /// Gets a generator of tables. The first columns are the required Shopify columns, further columns are
    /// <c>Extra {n}</c>, and every record has at least one non-empty cell so the parser returns it.
    /// </summary>
    /// <returns>The generator.</returns>
    public static Gen<CsvTable> Table()
    {
        return Gen.Int[MinimumColumns, MaximumColumns].SelectMany(width =>
            s_genCell.List[width, width].List[1, MaximumRecords].Select(records => BuildTable(width, records)));
    }

    /// <summary>Gets a generator of tables together with their CSV text.</summary>
    /// <returns>The generator.</returns>
    public static Gen<CsvTextCase> Text()
    {
        return Table().Select(table => new CsvTextCase(table, CsvWriter.Format(table, neutralizeFormulas: false)));
    }

    private static CsvTable BuildTable(int width, List<List<string>> records)
    {
        var header = new List<string>(s_requiredColumns);
        for (int index = MinimumColumns; index < width; index++)
        {
            header.Add($"Extra {index}");
        }

        IReadOnlyList<string>[] rows = records
            .Select(record => (IReadOnlyList<string>)record
                .Select((value, position) => position == 0 && record.All(cell => cell.Length == 0) ? "x" : value)
                .ToArray())
            .ToArray();
        return new CsvTable(header, rows);
    }
}
