using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class CsvParserTests
{
    private const string Header = "Handle,Title,Variant SKU";

    private static readonly string[] s_requiredColumns = ["Handle", "Title", "Variant SKU"];
    private static readonly string?[] s_mugValues = ["mug", "Mug", "SKU1"];
    private static readonly string?[] s_retainedMugValues = ["mug", "Mug", "S1"];
    private static readonly string[] s_notImported = ["Cost per item"];
    private static readonly int[] s_keptRecordNumbers = [1, 4];
    private static readonly int[] s_emptyRecordLines = [3, 4];
    private static readonly string?[] s_quotedValues = ["a\"b,c", "line1\r\nline2 \u2033 caf\u00e9 \u201cx\u201d", string.Empty];

    [Fact]
    public void Parse_CrlfAndLfRecords_ReturnsRecordsWithNumbersAndLines()
    {
        ImportFileResult<CsvParseResult> result = Parse(Header + "\r\nmug,Mug,SKU1\nbowl,Bowl,SKU2\r\n");

        CsvParseResult parsed = Assert.IsType<CsvParseResult>(Success(result));
        Assert.Equal(s_requiredColumns, parsed.Header.Columns);
        Assert.Collection(
            parsed.Records,
            first =>
            {
                Assert.Equal(1, first.RecordNumber);
                Assert.Equal(2, first.LineNumber);
                Assert.Equal(s_mugValues, first.Values);
            },
            second =>
            {
                Assert.Equal(2, second.RecordNumber);
                Assert.Equal(3, second.LineNumber);
            });
    }

    [Fact]
    public void Parse_QuotedFieldsWithQuotesCommasLineBreaksAndNonAscii_ReturnsUnchanged()
    {
        string text = Header + "\r\n\"a\"\"b,c\",\"line1\r\nline2 \u2033 caf\u00e9 \u201cx\u201d\",\"\"\r\nnext,N,S\r\n";

        CsvParseResult parsed = Success(Parse(text));

        Assert.Equal(s_quotedValues, parsed.Records[0].Values);
        Assert.Equal(2, parsed.Records[0].LineNumber);
        Assert.Equal(2, parsed.Records[1].RecordNumber);
        Assert.Equal(4, parsed.Records[1].LineNumber);
    }

    [Fact]
    public void Parse_FinalEmptyLine_IsIgnored()
    {
        CsvParseResult parsed = Success(Parse(Header + "\nmug,Mug,S1\n"));

        Assert.Single(parsed.Records);
        Assert.Equal(0, parsed.EmptyRecordCount);
    }

    [Fact]
    public void Parse_EmptyRecordInMiddle_IsCountedAndSkipped()
    {
        CsvParseResult parsed = Success(Parse(Header + "\nmug,Mug,S1\n,,\n\"\",\"\",\"\"\nbowl,Bowl,S2"));

        Assert.Equal(s_keptRecordNumbers, parsed.Records.Select(record => record.RecordNumber));
        Assert.Equal(2, parsed.EmptyRecordCount);
        Assert.Equal(s_emptyRecordLines, parsed.EmptyRecords.Select(record => record.LineNumber));
    }

    [Fact]
    public void Parse_StrayQuoteInUnquotedField_SkipsOnlyThatRecord()
    {
        CsvParseResult parsed = Success(Parse(Header + "\nbad,5\" board,S1\ngood,Good,S2\n"));

        CsvRecordError error = Assert.Single(parsed.RecordErrors);
        Assert.Equal(1, error.RecordNumber);
        Assert.Equal(2, error.LineNumber);
        Assert.Equal(CsvRecordErrorCodes.StrayQuote, error.Code);
        CsvRecord good = Assert.Single(parsed.Records);
        Assert.Equal(2, good.RecordNumber);
    }

    [Fact]
    public void Parse_TextAfterClosingQuote_SkipsOnlyThatRecord()
    {
        CsvParseResult parsed = Success(Parse(Header + "\nbad,\"x\"y,S1\ngood,Good,S2\n"));

        CsvRecordError error = Assert.Single(parsed.RecordErrors);
        Assert.Equal(CsvRecordErrorCodes.TextAfterClosingQuote, error.Code);
        Assert.Equal(2, Assert.Single(parsed.Records).RecordNumber);
    }

    [Fact]
    public void Parse_FieldCountMismatch_SkipsRecordAndStatesCounts()
    {
        CsvParseResult parsed = Success(Parse(Header + "\nbad,Only\ngood,Good,S2\n"));

        CsvRecordError error = Assert.Single(parsed.RecordErrors);
        Assert.Equal(CsvRecordErrorCodes.FieldCountMismatch, error.Code);
        Assert.Contains("2", error.Description, StringComparison.Ordinal);
        Assert.Contains("3", error.Description, StringComparison.Ordinal);
        Assert.Single(parsed.Records);
    }

    [Fact]
    public void Parse_UnclosedQuote_RejectsFileWithStartLine()
    {
        ImportFileResult<CsvParseResult> result = Parse(Header + "\nok,Ok,S1\nbad,\"never closed,S2\nmore\n");

        Assert.False(result.IsSuccess);
        Assert.Equal(ImportFileErrorCode.UnclosedQuote, result.Error.Code);
        Assert.Equal(3, result.Error.LineNumber);
        Assert.Equal(2, result.Error.RecordNumber);
    }

    [Fact]
    public void Parse_UnretainedColumn_NeverStoresItsCells()
    {
        const string sentinel = "COST-SENTINEL-7731.19";
        string text = "Handle,Cost per item,Title,Variant SKU\nmug," + sentinel + ",Mug,S1\n";

        CsvParseResult parsed = Success(CsvParser.Parse(text, CsvLimits.Default, ShopifyColumns.IsRetained));

        Assert.Equal(s_requiredColumns, parsed.Header.RetainedColumns);
        Assert.Equal(s_notImported, parsed.Header.NotImportedColumns);
        Assert.Equal(s_retainedMugValues, parsed.Records[0].Values);
        Assert.DoesNotContain(sentinel, string.Join('|', parsed.Records[0].Values), StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_RetainPredicate_IsEvaluatedOncePerHeaderColumn()
    {
        var calls = new List<string>();

        Success(CsvParser.Parse(
            Header + "\na,b,c\nd,e,f\n",
            CsvLimits.Default,
            header =>
            {
                calls.Add(header);
                return true;
            }));

        Assert.Equal(s_requiredColumns, calls);
    }

    [Fact]
    public void Parse_NullRetain_KeepsEveryColumn()
    {
        CsvParseResult parsed = Success(Parse("Handle,Title,Variant SKU,Tags\nm,M,S,t\n"));

        Assert.Equal(4, parsed.Records[0].Values.Count);
        Assert.Empty(parsed.Header.NotImportedColumns);
    }

    [Fact]
    public void Parse_HeaderMatchingTrimsAndIgnoresCase()
    {
        ImportFileResult<CsvParseResult> result = Parse(" handle ,TITLE,variant sku\nm,M,S\n");

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Parse_DuplicateHeader_RejectsFileNamingColumn()
    {
        ImportFileResult<CsvParseResult> result = Parse("Handle,Title,Variant SKU,title\nm,M,S,x\n");

        Assert.Equal(ImportFileErrorCode.DuplicateColumn, result.Error.Code);
        Assert.Equal("title", result.Error.Column);
    }

    [Fact]
    public void Parse_MissingRequiredColumns_NamesEachOne()
    {
        ImportFileResult<CsvParseResult> result = Parse("Handle,Tags\nm,t\n");

        Assert.Equal(ImportFileErrorCode.MissingRequiredColumn, result.Error.Code);
        Assert.Contains("Title", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("Variant SKU", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Handle,", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_EmptyText_RejectsAsEmpty()
    {
        Assert.Equal(ImportFileErrorCode.Empty, Parse(string.Empty).Error.Code);
    }

    [Theory]
    [InlineData("Handle,Title,Variant SKU")]
    [InlineData("Handle,Title,Variant SKU\r\n")]
    public void Parse_HeaderOnly_RejectsAsNoDataRecords(string text)
    {
        Assert.Equal(ImportFileErrorCode.NoDataRecords, Parse(text).Error.Code);
    }

    [Theory]
    [InlineData(10_000, true)]
    [InlineData(10_001, false)]
    public void Parse_RecordCountAtAndOverLimit_AcceptsOrRejects(int count, bool accepted)
    {
        string text = Header + "\n" + string.Concat(Enumerable.Repeat("a,b,c\n", count));

        ImportFileResult<CsvParseResult> result = Parse(text);

        Assert.Equal(accepted, result.IsSuccess);
        if (!accepted)
        {
            Assert.Equal(ImportFileErrorCode.TooManyRecords, result.Error.Code);
            Assert.Equal(10_000, result.Error.Limit);
        }
    }

    [Theory]
    [InlineData(250, true)]
    [InlineData(251, false)]
    public void Parse_ColumnCountAtAndOverLimit_AcceptsOrRejects(int columns, bool accepted)
    {
        string header = Header + string.Concat(Enumerable.Range(0, columns - 3).Select(index => ",Extra" + index));
        string row = string.Join(',', Enumerable.Repeat("x", columns));

        ImportFileResult<CsvParseResult> result = Parse(header + "\n" + row + "\n");

        Assert.Equal(accepted, result.IsSuccess);
        if (!accepted)
        {
            Assert.Equal(ImportFileErrorCode.TooManyColumns, result.Error.Code);
            Assert.Equal(251, result.Error.Found);
        }
    }

    [Theory]
    [InlineData(65_536, true)]
    [InlineData(65_537, false)]
    public void Parse_FieldLengthAtAndOverLimit_AcceptsOrRejects(int length, bool accepted)
    {
        string text = Header + "\nok,Ok,S1\nm," + new string('x', length) + ",S2\n";

        ImportFileResult<CsvParseResult> result = Parse(text);

        Assert.Equal(accepted, result.IsSuccess);
        if (!accepted)
        {
            Assert.Equal(ImportFileErrorCode.FieldTooLong, result.Error.Code);
            Assert.Equal(2, result.Error.RecordNumber);
            Assert.Equal(3, result.Error.LineNumber);
            Assert.Equal("Title", result.Error.Column);
        }
    }

    [Fact]
    public void Parse_OversizedFieldInUnretainedColumn_StillRejectsFile()
    {
        string text = "Handle,Title,Variant SKU,Tags\nm,M,S," + new string('x', 65_537) + "\n";

        ImportFileResult<CsvParseResult> result = CsvParser.Parse(text, CsvLimits.Default, ShopifyColumns.IsRetained);

        Assert.Equal(ImportFileErrorCode.FieldTooLong, result.Error.Code);
    }

    [Fact]
    public void Parse_FileLevelErrorAfterGoodRecords_ReturnsNoPartialRecords()
    {
        ImportFileResult<CsvParseResult> result = Parse(Header + "\na,b,c\na,b,c\na,\"b,c");

        Assert.False(result.IsSuccess);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    private static ImportFileResult<CsvParseResult> Parse(string text)
    {
        return CsvParser.Parse(text, CsvLimits.Default, retain: null);
    }

    private static CsvParseResult Success(ImportFileResult<CsvParseResult> result)
    {
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }
}
