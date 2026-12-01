using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 1 (requirements 2.1, 2.2, 2.12, 2.14, 2.15): <em>CSV round trip.</em> For any valid
/// header and any set of non-empty records, parsing the output of
/// <see cref="CsvWriter.Format"/> (without formula neutralization) returns the original header and
/// records, whatever commas, quotes, CR, LF, tabs, formula characters, and empty cells they hold.
/// Pure value test; no storage or application startup is needed.
/// </summary>
public sealed class CsvRoundTripPropertyTests
{
    private const int Iterations = 300;

    private const int MinimumColumns = 3;

    private const int MaximumColumns = 7;

    private const int MaximumRecords = 6;

    private const string CellAlphabet = "aZ1 ,\"\r\n\t=+-@'\u00E9";

    private static readonly string[] s_requiredColumns = ["Handle", "Title", "Variant SKU"];

    private static readonly Gen<string> s_genCell = Gen.String[Gen.Char[CellAlphabet], 0, 8];

    /// <summary>
    /// A header and records of one shared width. The first three columns are the required Shopify
    /// columns; any further column is named by its index plus arbitrary text, so names stay unique.
    /// </summary>
    private static readonly Gen<CsvTable> s_genTable =
        Gen.Int[MinimumColumns, MaximumColumns].SelectMany(width =>
            Gen.Select(
                s_genCell.List[width - MinimumColumns, width - MinimumColumns],
                s_genCell.List[width, width].List[1, MaximumRecords])
            .Select(parts => BuildTable(parts.Item1, parts.Item2)));

    [Fact]
    public void Format_AnyHeaderAndNonEmptyRecords_ParsesBackToTheOriginal()
    {
        s_genTable.Sample(
            table =>
            {
                string text = CsvWriter.Format(table, neutralizeFormulas: false);

                ImportFileResult<CsvParseResult> result = CsvParser.Parse(text, CsvLimits.Default, retain: null);

                Assert.True(result.IsSuccess);
                CsvParseResult parsed = result.Value;
                Assert.Equal(table.Header, parsed.Header.Columns);
                Assert.Empty(parsed.RecordErrors);
                Assert.Empty(parsed.EmptyRecords);
                Assert.Equal(table.Records.Count, parsed.Records.Count);
                for (int index = 0; index < table.Records.Count; index++)
                {
                    Assert.Equal(index + 1, parsed.Records[index].RecordNumber);
                    Assert.Equal(table.Records[index], parsed.Records[index].Values);
                }
            },
            iter: Iterations);
    }

    private static CsvTable BuildTable(List<string> extraColumnTexts, List<List<string>> records)
    {
        var header = new List<string>(s_requiredColumns);
        for (int index = 0; index < extraColumnTexts.Count; index++)
        {
            header.Add($"{index}:{extraColumnTexts[index]}");
        }

        // A record whose fields are all empty is reported as an empty record, not returned, so keep
        // at least one value in every generated record.
        IReadOnlyList<string>[] rows = records
            .Select(record => (IReadOnlyList<string>)(record.All(value => value.Length == 0)
                ? record.Select((value, position) => position == 0 ? "x" : value).ToArray()
                : record.ToArray()))
            .ToArray();
        return new CsvTable(header, rows);
    }
}
