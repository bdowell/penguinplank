using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

/// <summary>
/// Example tests that run the committed synthetic Shopify export through CsvDecoder, CsvParser, and
/// ShopifyRecordReader (Requirements 1 and 19.7).
/// </summary>
public sealed class SyntheticShopifyFixtureParsingTests
{
    private const string TwoOptionHandle = "cherry-cutting-board";

    private static readonly int[] s_expectedLineNumbers = [2, 8, 9, 10, 12, 13, 14, 15, 16];
    private static readonly string[] s_expectedStatuses = ["active", "archived", "draft", "unlisted"];
    private static readonly string[] s_expectedPublished = ["false", "true"];
    private static readonly string[] s_walnutHandles = ["walnut-board", "walnut-board-2"];
    private static readonly string[] s_duplicateSkuHandles = ["maple-cheese-board", "oak-serving-tray"];

    [Fact]
    public void Fixture_Header_HasMoreThan100ColumnsIncludingMetafieldsAndCost()
    {
        CsvHeader header = ParseFixture().Header;

        Assert.True(header.Columns.Count > 100, $"Expected more than 100 columns but found {header.Columns.Count}.");
        Assert.True(header.Columns.Count(ShopifyColumns.IsMetafield) >= 2);
        Assert.Contains(header.Columns, column => column.Contains("(product.metafields.", StringComparison.Ordinal));
        Assert.Contains(header.Columns, column => column.Contains("(variant.metafields.", StringComparison.Ordinal));
        Assert.Contains("Variant Barcodes", header.RetainedColumns);
        Assert.Contains("Cost per item", header.NotImportedColumns);
    }

    [Fact]
    public void Fixture_CostPerItemSentinel_IsInFileButNeverInParsedRecords()
    {
        byte[] bytes = SyntheticShopifyFixture.ReadBytes();
        string text = CsvDecoder.Decode(bytes).Value;

        CsvParseResult parsed = Parse(text);
        IReadOnlyList<ShopifyRecord> records = ShopifyRecordReader.Read(parsed);

        Assert.Contains(SyntheticShopifyFixture.CostSentinel, text, StringComparison.Ordinal);
        Assert.DoesNotContain(
            parsed.Records.SelectMany(record => record.Values),
            value => value is not null && value.Contains(SyntheticShopifyFixture.CostSentinel, StringComparison.Ordinal));
        Assert.DoesNotContain(
            records,
            record => record.ToString().Contains(SyntheticShopifyFixture.CostSentinel, StringComparison.Ordinal));
    }

    [Fact]
    public void Fixture_Parse_ReturnsEveryRecordWithStartLines()
    {
        CsvParseResult parsed = ParseFixture();

        Assert.Empty(parsed.RecordErrors);
        Assert.Equal(0, parsed.EmptyRecordCount);
        Assert.Equal(Enumerable.Range(1, s_expectedLineNumbers.Length), parsed.Records.Select(record => record.RecordNumber));
        Assert.Equal(s_expectedLineNumbers, parsed.Records.Select(record => record.LineNumber));
    }

    [Fact]
    public void Fixture_TwoOptionProduct_HasOptionNamesOnFirstRecordOnlyAndAnImageOnlyRecord()
    {
        ShopifyRecord[] group = ReadFixture().Where(record => record.Handle == TwoOptionHandle).ToArray();

        Assert.Equal(3, group.Length);
        Assert.Equal("Cherry Cutting Board 13\u2033 x 9\u2033", group[0].Title);
        Assert.Equal("Size", group[0].OptionNames[0]);
        Assert.Equal("Wood", group[0].OptionNames[1]);
        Assert.Equal("Small", group[0].OptionValues[0]);

        Assert.Equal(string.Empty, group[1].Title);
        Assert.Equal(string.Empty, group[1].OptionNames[0]);
        Assert.Equal("Large", group[1].OptionValues[0]);
        Assert.Equal("Cherry", group[1].OptionValues[1]);
        Assert.Equal("CB-CHR-L", group[1].VariantSku);

        Assert.Equal(string.Empty, group[2].VariantSku);
        Assert.Equal(string.Empty, group[2].OptionValues[0]);
        Assert.Equal("https://example.invalid/images/cherry-2.jpg", group[2].ImageSrc);
    }

    [Fact]
    public void Fixture_MultiLineHtml_KeepsLineBreaksEntitiesQuotesAndNonAscii()
    {
        IReadOnlyList<ShopifyRecord> records = ReadFixture();
        string cherryBody = records[0].BodyHtml ?? string.Empty;
        string mapleBody = Single(records, "maple-cheese-board").BodyHtml ?? string.Empty;

        Assert.Equal(5, cherryBody.Count(character => character == '\n'));
        Assert.Contains("&amp;", cherryBody, StringComparison.Ordinal);
        Assert.Contains("Says \"Made in the shop\"", cherryBody, StringComparison.Ordinal);
        Assert.Contains("13\u2033 x 9\u2033", cherryBody, StringComparison.Ordinal);
        Assert.Contains("Caf\u00e9-style", mapleBody, StringComparison.Ordinal);
        Assert.Equal(2, mapleBody.Split('\n').Length);
    }

    [Fact]
    public void Fixture_DefaultTitleProduct_HasSingleDefaultVariant()
    {
        ShopifyRecord maple = Single(ReadFixture(), "maple-cheese-board");

        Assert.Equal("Title", maple.OptionNames[0]);
        Assert.Equal("Default Title", maple.OptionValues[0]);
        Assert.Equal("CB-MAP-1", maple.VariantSku);
    }

    [Fact]
    public void Fixture_BlankSkuRecord_HasSkuLikeValueInVariantBarcodes()
    {
        ShopifyRecord keychain = Single(ReadFixture(), "cherry-keychain");

        Assert.Equal(string.Empty, keychain.VariantSku);
        Assert.Equal("KC-CHERRY-01", keychain.VariantBarcodes);
        Assert.Equal(string.Empty, keychain.Type);
    }

    [Fact]
    public void Fixture_DuplicateSku_AppearsUnderTwoHandles()
    {
        string?[] handles = ReadFixture()
            .Where(record => record.VariantSku == "CB-MAP-1")
            .Select(record => record.Handle)
            .ToArray();

        Assert.Equal(s_duplicateSkuHandles, handles);
    }

    [Fact]
    public void Fixture_EqualTitles_HaveDifferentHandles()
    {
        string?[] handles = ReadFixture()
            .Where(record => record.Title == "Walnut Board")
            .Select(record => record.Handle)
            .ToArray();

        Assert.Equal(s_walnutHandles, handles);
    }

    [Fact]
    public void Fixture_MismatchedHandleAndLeadingZeroBarcode_AreReadAsText()
    {
        ShopifyRecord hickory = Single(ReadFixture(), "hickory-wood-cheese-board");

        Assert.Equal("Hickory Charcuterie Board", hickory.Title);
        Assert.Equal("01234567", hickory.VariantBarcodes);
        Assert.Equal("00123456", ReadFixture()[0].VariantBarcodes);
    }

    [Fact]
    public void Fixture_StatusAndPublished_CoverEveryShopifyValue()
    {
        IReadOnlyList<ShopifyRecord> products = ReadFixture()
            .Where(record => !string.IsNullOrEmpty(record.Title))
            .ToArray();

        Assert.Equal(s_expectedStatuses, products.Select(record => record.Status).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(s_expectedPublished, products.Select(record => record.Published).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal("archived", Single(products, "oak-serving-tray").Status);
    }

    [Fact]
    public void Fixture_QuotedEmptyCell_IsReadAsEmptyString()
    {
        string text = CsvDecoder.Decode(SyntheticShopifyFixture.ReadBytes()).Value;
        CsvParseResult parsed = CsvParser.Parse(text, CsvLimits.Default, retain: null).Value;
        int vendor = IndexOfColumn(parsed.Header.Columns, "Vendor");
        int productCategory = IndexOfColumn(parsed.Header.Columns, "Product Category");

        Assert.Equal(string.Empty, parsed.Records[0].Values[productCategory]);
        Assert.Equal(string.Empty, parsed.Records[1].Values[vendor]);
    }

    [Fact]
    public void Fixture_WithUtf8Bom_ParsesTheSameRecords()
    {
        byte[] bytes = SyntheticShopifyFixture.ReadBytes();
        byte[] withBom = [0xEF, 0xBB, 0xBF, .. bytes];

        Assert.False(bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]));
        IReadOnlyList<ShopifyRecord> plain = ShopifyRecordReader.Read(Parse(CsvDecoder.Decode(bytes).Value));
        IReadOnlyList<ShopifyRecord> bom = ShopifyRecordReader.Read(Parse(CsvDecoder.Decode(withBom).Value));

        Assert.Equal(plain.Select(Summarize), bom.Select(Summarize));
        Assert.Equal(TwoOptionHandle, bom[0].Handle);
    }

    private static CsvParseResult Parse(string text)
    {
        ImportFileResult<CsvParseResult> result = CsvParser.Parse(text, CsvLimits.Default, ShopifyColumns.IsRetained);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }

    private static CsvParseResult ParseFixture()
    {
        ImportFileResult<string> decoded = CsvDecoder.Decode(SyntheticShopifyFixture.ReadBytes());
        Assert.True(decoded.IsSuccess, decoded.IsSuccess ? null : decoded.Error.Message);
        return Parse(decoded.Value);
    }

    private static IReadOnlyList<ShopifyRecord> ReadFixture()
    {
        return ShopifyRecordReader.Read(ParseFixture());
    }

    private static ShopifyRecord Single(IEnumerable<ShopifyRecord> records, string handle)
    {
        return Assert.Single(records, record => record.Handle == handle);
    }

    private static string Summarize(ShopifyRecord record)
    {
        return string.Join(
            "|",
            record.LineNumber,
            record.Handle,
            record.Title,
            record.BodyHtml,
            record.VariantSku,
            record.VariantBarcodes,
            string.Join(",", record.OptionNames),
            string.Join(",", record.OptionValues));
    }

    private static int IndexOfColumn(IReadOnlyList<string> columns, string name)
    {
        for (int index = 0; index < columns.Count; index++)
        {
            if (columns[index] == name)
            {
                return index;
            }
        }

        throw new InvalidOperationException($"The fixture has no column named {name}.");
    }
}
