using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class ShopifyRecordReaderTests
{
    private static readonly string?[] s_expectedNames = ["Size", string.Empty, "Color"];
    private static readonly string?[] s_expectedValues = ["Large", string.Empty, "Red"];
    private static readonly string?[] s_absentOptions = [null, null, null];

    [Fact]
    public void Read_FullRow_ProjectsEveryRetainedColumnAndPreservesPositions()
    {
        const string text = "Handle,Title,Body (HTML),Type,Status,Option1 Name,Option1 Value,Option2 Name,Option2 Value,Option3 Name,Option3 Value,Variant SKU,Variant Price,Variant Barcodes,Image Src,Published\r\n"
            + "mug,Mug,<p>x</p>,Cups,active,Size,Large,,,Color,Red,S1,9.50,123,http://i/x.png,true\r\n";

        IReadOnlyList<ShopifyRecord> records = ShopifyRecordReader.Read(Parse(text));

        ShopifyRecord record = Assert.Single(records);
        Assert.Equal(1, record.RecordNumber);
        Assert.Equal(2, record.LineNumber);
        Assert.Equal("mug", record.Handle);
        Assert.Equal("Mug", record.Title);
        Assert.Equal("<p>x</p>", record.BodyHtml);
        Assert.Equal("Cups", record.Type);
        Assert.Equal("active", record.Status);
        Assert.Equal(s_expectedNames, record.OptionNames);
        Assert.Equal(s_expectedValues, record.OptionValues);
        Assert.Equal("S1", record.VariantSku);
        Assert.Equal("9.50", record.VariantPrice);
        Assert.Equal("123", record.VariantBarcodes);
        Assert.Equal("http://i/x.png", record.ImageSrc);
        Assert.Equal("true", record.Published);
    }

    [Fact]
    public void Read_AbsentColumnsAndCostPerItem_AreNullAndNeverExposed()
    {
        const string text = "Cost per item,variant sku,HANDLE,Title\r\nSECRET-COST,S1,mug,Mug\r\n";

        ShopifyRecord record = Assert.Single(ShopifyRecordReader.Read(Parse(text)));

        Assert.Equal("mug", record.Handle);
        Assert.Equal("S1", record.VariantSku);
        Assert.Null(record.BodyHtml);
        Assert.Null(record.VariantPrice);
        Assert.Equal(s_absentOptions, record.OptionNames);
        Assert.Equal(s_absentOptions, record.OptionValues);
        Assert.DoesNotContain("SECRET-COST", record.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Read_NullParseResult_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => ShopifyRecordReader.Read(null!));
    }

    private static CsvParseResult Parse(string text)
    {
        ImportFileResult<CsvParseResult> result = CsvParser.Parse(text, CsvLimits.Default, ShopifyColumns.IsRetained);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }
}
