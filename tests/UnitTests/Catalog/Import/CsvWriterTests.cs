using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class CsvWriterTests
{
    // The parser requires these three columns, so the round-trip tables use them.
    private static readonly string[] s_header = ["Handle", "Title", "Variant SKU"];
    private static readonly string[] s_specialRecord = ["a,b", "say \"hi\"", "line1\r\nline2"];
    private static readonly string[] s_lineFeedRecord = ["p", "q\nr", "s"];
    private static readonly string[] s_formulaRecord = ["=SUM(A1)", "+1", "-x"];
    private static readonly string[] s_otherFormulaRecord = ["@a", "\tb", "\rc"];
    private static readonly string[] s_plainRecord = ["a=b", "c", string.Empty];
    private static readonly string[] s_roundTripPlainRecord = ["a=b", "c", "x"];
    private static readonly string[] s_neutralizedFormulaRecord = ["'=SUM(A1)", "'+1", "'-x"];
    private static readonly string[] s_neutralizedOtherRecord = ["'@a", "'\tb", "'\rc"];
    private static readonly string[] s_shortRecord = ["only"];

    [Fact]
    public void Format_FieldsWithSpecialCharacters_QuotesOnlyThose()
    {
        var table = new CsvTable(s_header, [s_specialRecord, s_lineFeedRecord]);

        string text = CsvWriter.Format(table, neutralizeFormulas: false);

        Assert.Equal(
            "Handle,Title,Variant SKU\r\n\"a,b\",\"say \"\"hi\"\"\",\"line1\r\nline2\"\r\np,\"q\nr\",s\r\n",
            text);
    }

    [Fact]
    public void Format_NeutralizeOff_ParsesBackToOriginalIncludingFormulaText()
    {
        var table = new CsvTable(
            s_header,
            [s_formulaRecord, s_otherFormulaRecord, s_roundTripPlainRecord, s_specialRecord]);

        CsvParseResult parsed = Parse(CsvWriter.Format(table, neutralizeFormulas: false));

        Assert.Equal(s_header, parsed.Header.Columns);
        Assert.Equal(table.Records.Count, parsed.Records.Count);
        for (int index = 0; index < table.Records.Count; index++)
        {
            Assert.Equal(table.Records[index], parsed.Records[index].Values);
        }
    }

    [Fact]
    public void Format_NeutralizeOn_PrefixesQuoteAndParserKeepsIt()
    {
        var table = new CsvTable(s_header, [s_formulaRecord, s_otherFormulaRecord, s_plainRecord]);

        CsvParseResult parsed = Parse(CsvWriter.Format(table, neutralizeFormulas: true));

        Assert.Equal(s_neutralizedFormulaRecord, parsed.Records[0].Values);
        Assert.Equal(s_neutralizedOtherRecord, parsed.Records[1].Values);
        Assert.Equal(s_plainRecord, parsed.Records[2].Values);
    }

    [Theory]
    [InlineData("=1", "'=1")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@a", "'@a")]
    [InlineData("\ta", "'\ta")]
    [InlineData("\ra", "'\ra")]
    [InlineData("a=1", "a=1")]
    [InlineData("'=1", "'=1")]
    [InlineData("", "")]
    public void Neutralize_Field_PrefixesQuoteOnlyWhenItStartsWithFormulaCharacter(string field, string expected)
    {
        Assert.Equal(expected, CsvWriter.Neutralize(field));
    }

    [Fact]
    public void Format_RecordWithWrongFieldCount_Throws()
    {
        var table = new CsvTable(s_header, [s_shortRecord]);

        Assert.Throws<ArgumentException>(() => CsvWriter.Format(table, neutralizeFormulas: false));
    }

    private static CsvParseResult Parse(string text)
    {
        ImportFileResult<CsvParseResult> result = CsvParser.Parse(text, CsvLimits.Default, retain: null);
        Assert.True(result.IsSuccess);
        return result.Value;
    }
}
