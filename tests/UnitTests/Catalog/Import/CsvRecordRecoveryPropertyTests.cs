using System.Text;
using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Property 4 (requirements 2.3, 2.4, 2.5): <em>Record-level recovery.</em> For any valid CSV into
/// which bad records (a stray quote inside an unquoted field, or a field count different from the
/// header) are inserted at arbitrary positions, <see cref="CsvParser.Parse"/> returns every good
/// record unchanged and in order, returns one record error per bad record with its Record_Number
/// and Line_Number, and an unclosed quoted field at the end rejects the file with the Line_Number
/// where that field started. Pure value test; no storage or application startup is needed.
/// </summary>
public sealed class CsvRecordRecoveryPropertyTests
{
    private const int Iterations = 300;

    private const int ColumnCount = 3;

    private const int GoodKindLimit = 2;

    private const int StrayQuoteKind = 2;

    private const string HeaderText = "Handle,Title,Variant SKU";

    private const string GoodCellAlphabet = "aZ1 ,\"\r\n";

    private const string PlainAlphabet = "aZ1 ";

    private const string PlainCell = "k";

    private const string UnclosedTail = "k,\"open";

    private static readonly int[] s_wrongFieldCounts = [1, 2, 4, 5];

    private static readonly Gen<string> s_genCell = Gen.String[Gen.Char[GoodCellAlphabet], 0, 6];

    private static readonly Gen<Item> s_genItem =
        Gen.Select(Gen.Int[0, 3], s_genCell.List[ColumnCount, ColumnCount], Gen.Int[0, 3])
        .Select(parts => new Item(parts.Item1, parts.Item2.ToArray(), parts.Item3));

    /// <summary>
    /// A file of good and bad records in arbitrary order. The layout code picks LF or CRLF line
    /// breaks, an optional final line break, and whether the file ends with an unclosed quoted field.
    /// </summary>
    private static readonly Gen<Scenario> s_genScenario =
        Gen.Select(Gen.Int[0, 7], s_genItem.List[1, 10])
        .Select(parts => BuildScenario(
            useCrlf: (parts.Item1 & 1) != 0,
            trailingNewline: (parts.Item1 & 2) != 0,
            unclosedTail: (parts.Item1 & 4) != 0,
            items: parts.Item2));

    // Feature: catalog-csv-import, Property 4: Record-level recovery
    [Fact]
    public void Parse_BadRecordsAtAnyPosition_RecoversPerRecordAndRejectsUnclosedQuote()
    {
        s_genScenario.Sample(
            scenario =>
            {
                ImportFileResult<CsvParseResult> result = CsvParser.Parse(scenario.Text, CsvLimits.Default, retain: null);

                if (scenario.UnclosedTail)
                {
                    Assert.False(result.IsSuccess);
                    Assert.Equal(ImportFileErrorCode.UnclosedQuote, result.Error.Code);
                    Assert.Equal(scenario.UnclosedLine, result.Error.LineNumber);
                    return;
                }

                Assert.True(result.IsSuccess);
                CsvParseResult parsed = result.Value;
                Assert.Equal(scenario.Good.Count, parsed.Records.Count);
                for (int index = 0; index < scenario.Good.Count; index++)
                {
                    Assert.Equal(scenario.Good[index].RecordNumber, parsed.Records[index].RecordNumber);
                    Assert.Equal(scenario.Good[index].LineNumber, parsed.Records[index].LineNumber);
                    Assert.Equal(scenario.Good[index].Values, parsed.Records[index].Values);
                }

                Assert.Equal(scenario.Bad.Count, parsed.RecordErrors.Count);
                for (int index = 0; index < scenario.Bad.Count; index++)
                {
                    Assert.Equal(scenario.Bad[index].RecordNumber, parsed.RecordErrors[index].RecordNumber);
                    Assert.Equal(scenario.Bad[index].LineNumber, parsed.RecordErrors[index].LineNumber);
                    Assert.Equal(scenario.Bad[index].Code, parsed.RecordErrors[index].Code);
                }

                Assert.Empty(parsed.EmptyRecords);
            },
            iter: Iterations);
    }

    private static Scenario BuildScenario(bool useCrlf, bool trailingNewline, bool unclosedTail, List<Item> items)
    {
        string newline = useCrlf ? "\r\n" : "\n";
        var text = new StringBuilder(HeaderText);
        var good = new List<Expected>();
        var bad = new List<Expected>();
        int line = 2;
        for (int index = 0; index < items.Count; index++)
        {
            int recordNumber = index + 1;
            Rendered rendered = RenderItem(items[index]);
            var expected = new Expected(recordNumber, line, rendered.GoodValues, rendered.BadCode);
            (rendered.BadCode.Length == 0 ? good : bad).Add(expected);

            text.Append(newline).Append(rendered.Body);
            line += 1 + rendered.Body.Count(character => character == '\n');
        }

        if (unclosedTail)
        {
            // The quote opens after one plain field on the final record and is never closed.
            text.Append(newline).Append(UnclosedTail).Append(newline).Append('k');
        }
        else if (trailingNewline)
        {
            text.Append(newline);
        }

        return new Scenario(text.ToString(), good, bad, unclosedTail, line);
    }

    private static Rendered RenderItem(Item item)
    {
        if (item.Kind < GoodKindLimit)
        {
            // A record whose fields are all empty is reported as an empty record, so keep one value.
            string[] cells = item.Cells.All(cell => cell.Length == 0)
                ? ["x", item.Cells[1], item.Cells[2]]
                : item.Cells;
            return new Rendered(string.Join(',', cells.Select(Quote)), cells, string.Empty);
        }

        if (item.Kind == StrayQuoteKind)
        {
            // The field starts with a plain character, so the quote is inside an unquoted field.
            int column = item.Index % ColumnCount;
            string plain = new(item.Cells[column].Where(character => PlainAlphabet.Contains(character)).ToArray());
            string[] fields = [PlainCell, PlainCell, PlainCell];
            fields[column] = PlainCell + plain + "\"z";
            return new Rendered(string.Join(',', fields), [], CsvRecordErrorCodes.StrayQuote);
        }

        string body = string.Join(',', Enumerable.Repeat(PlainCell, s_wrongFieldCounts[item.Index]));
        return new Rendered(body, [], CsvRecordErrorCodes.FieldCountMismatch);
    }

    private static string Quote(string cell)
    {
        return "\"" + cell.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private sealed record Item(int Kind, string[] Cells, int Index);

    private sealed record Rendered(string Body, string[] GoodValues, string BadCode);

    private sealed record Expected(int RecordNumber, int LineNumber, string[] Values, string Code);

    private sealed record Scenario(string Text, List<Expected> Good, List<Expected> Bad, bool UnclosedTail, int UnclosedLine);
}
