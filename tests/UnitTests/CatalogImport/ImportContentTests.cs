using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Catalog.Import;

namespace UnitTests.CatalogImport;

public class ImportContentTests
{
    private const string CostSentinel = "COST-SENTINEL-7731.19";

    [Fact]
    public void ToParseResult_FromParseResult_RebuildsEquivalentParseResult()
    {
        // Arrange
        string text =
            "Handle,Cost per item,Title,Variant SKU\r\n"
            + "mug," + CostSentinel + ",Mug,S1\r\n"
            + ",,,\r\n"
            + "bowl,1,Bowl\r\n";
        CsvParseResult parsed = Parse(text);

        // Act
        CsvParseResult rebuilt = ImportContent.FromParseResult(parsed).ToParseResult();

        // Assert
        Assert.Single(parsed.RecordErrors);
        Assert.Single(parsed.EmptyRecords);
        Assert.Equal(parsed.Header.Columns, rebuilt.Header.Columns);
        Assert.Equal(parsed.Header.RetainedColumns, rebuilt.Header.RetainedColumns);
        Assert.Equal(["Cost per item"], rebuilt.Header.NotImportedColumns);
        Assert.Equal(parsed.Records, rebuilt.Records);
        Assert.Equal(parsed.RecordErrors, rebuilt.RecordErrors);
        Assert.Equal(parsed.EmptyRecords, rebuilt.EmptyRecords);
    }

    [Fact]
    public void FromParseResult_DiscardedColumn_HoldsNoDiscardedCellValue()
    {
        // Arrange
        CsvParseResult parsed = Parse("Handle,Cost per item,Title,Variant SKU\r\nmug," + CostSentinel + ",Mug,S1\r\n");

        // Act
        ImportContent content = ImportContent.FromParseResult(parsed);

        // Assert
        Assert.DoesNotContain(content.Records.SelectMany(record => record.Values), value => value == CostSentinel);
        Assert.Equal(["mug", "Mug", "S1"], content.Records.Single().Values);
    }

    private static CsvParseResult Parse(string text)
    {
        ImportFileResult<CsvParseResult> result = CsvParser.Parse(text, CsvLimits.Default, ShopifyColumns.IsRetained);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }
}
