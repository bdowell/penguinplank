using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 2 (requirement 2.16): <em>Spreadsheet neutralization.</em> For any table, parsing the
/// output of <see cref="CsvWriter.Format"/> with formula neutralization on returns the table in which
/// every field that begins with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, a tab, or a CR has gained
/// exactly one leading single quote and every other field is unchanged. Pure value test; no storage
/// or application startup is needed.
/// </summary>
public sealed class CsvNeutralizationPropertyTests
{
    private const int Iterations = 300;

    private const int MinimumColumns = 3;

    private const int MaximumColumns = 7;

    private const int MaximumRecords = 6;

    private const char Quote = '\'';

    private const string CellAlphabet = "aZ1 ,\"\r\n\t=+-@'\u00E9";

    private static readonly string[] s_requiredColumns = ["Handle", "Title", "Variant SKU"];

    private static readonly char[] s_formulaStartCharacters = ['=', '+', '-', '@', '\t', '\r'];

    private static readonly Gen<string> s_genCell = Gen.String[Gen.Char[CellAlphabet], 0, 8];

    /// <summary>
    /// A header and records of one shared width. The three required columns come first; any further
    /// column name is arbitrary text plus its index, so names stay unique and may start with a formula character.
    /// </summary>
    private static readonly Gen<CsvTable> s_genTable =
        Gen.Int[MinimumColumns, MaximumColumns].SelectMany(width =>
            Gen.Select(
                s_genCell.List[width - MinimumColumns, width - MinimumColumns],
                s_genCell.List[width, width].List[1, MaximumRecords])
            .Select(parts => BuildTable(parts.Item1, parts.Item2)));

    [Fact]
    public void Format_NeutralizeOn_ParsesBackWithExactlyOneQuoteOnFormulaStartingFields()
    {
        s_genTable.Sample(
            table =>
            {
                string text = CsvWriter.Format(table, neutralizeFormulas: true);

                ImportFileResult<CsvParseResult> result = CsvParser.Parse(text, CsvLimits.Default, retain: null);

                Assert.True(result.IsSuccess);
                CsvParseResult parsed = result.Value;
                Assert.Equal(table.Header.Select(ExpectedField).ToArray(), parsed.Header.Columns);
                Assert.Empty(parsed.RecordErrors);
                Assert.Equal(table.Records.Count, parsed.Records.Count);
                for (int index = 0; index < table.Records.Count; index++)
                {
                    Assert.Equal(table.Records[index].Select(ExpectedField).ToArray(), parsed.Records[index].Values);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Neutralize_AnyText_PrefixesExactlyOneQuoteOnlyWhenItStartsWithAFormulaCharacter()
    {
        s_genCell.Sample(
            field =>
            {
                string neutralized = CsvWriter.Neutralize(field);

                Assert.Equal(ExpectedField(field), neutralized);
                if (neutralized.Length == field.Length)
                {
                    Assert.Equal(field, neutralized);
                }
                else
                {
                    Assert.Equal(field.Length + 1, neutralized.Length);
                    Assert.Equal(Quote, neutralized[0]);
                    Assert.Equal(field, neutralized[1..]);
                }
            },
            iter: Iterations);
    }

    private static string ExpectedField(string field)
    {
        return field.Length > 0 && Array.IndexOf(s_formulaStartCharacters, field[0]) >= 0
            ? Quote + field
            : field;
    }

    private static CsvTable BuildTable(List<string> extraColumnTexts, List<List<string>> records)
    {
        var header = new List<string>(s_requiredColumns);
        for (int index = 0; index < extraColumnTexts.Count; index++)
        {
            header.Add($"{extraColumnTexts[index]}{index}");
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
