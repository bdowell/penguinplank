using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class ImportReportBuilderTests
{
    private static readonly string[] s_expectedHeader =
        ["Record_Number", "Line_Number", "Handle", "SKU", "Severity", "Code", "Column", "Description"];

    [Fact]
    public void Build_EmptyPlan_ReturnsHeaderOnly()
    {
        CsvTable table = ImportReportBuilder.Build(CreatePlan());

        Assert.Equal(s_expectedHeader, table.Header);
        Assert.Empty(table.Records);
    }

    [Fact]
    public void Build_RowWithoutMessages_ProducesNoReportRow()
    {
        CsvTable table = ImportReportBuilder.Build(CreatePlan(CreateRow(1, 2, "oak-board", "SKU-1")));

        Assert.Empty(table.Records);
    }

    [Fact]
    public void Build_MessagesOnSeveralRows_ProducesOneRowPerMessageInOrder()
    {
        ImportMessage first = ImportMessage.Create(ImportMessageCodes.PriceInvalid, 1, 2, "Variant Price", "Price 'abc' is not a valid amount.");
        ImportMessage second = ImportMessage.Create(ImportMessageCodes.ValueTooLong, 1, 2, "Title", "Title exceeds 200 characters.");
        ImportMessage third = ImportMessage.Create(ImportMessageCodes.PriceInvalid, 2, 3, "Variant Price", "Price '1,2,3' is not a valid amount.");
        ImportPlan plan = CreatePlan(
            CreateRow(1, 2, "oak-board", "SKU-1", first, second),
            CreateRow(2, 3, "keychain", null, third));

        CsvTable table = ImportReportBuilder.Build(plan);

        Assert.Equal(3, table.Records.Count);
        Assert.Equal(
            ["1", "2", "oak-board", "SKU-1", "Error", "PRICE_INVALID", "Variant Price", "Price 'abc' is not a valid amount."],
            table.Records[0]);
        Assert.Equal("VALUE_TOO_LONG", table.Records[1][5]);
        Assert.Equal(["2", "3", "keychain", string.Empty], table.Records[2].Take(4));
    }

    [Fact]
    public void Build_MessageWithoutColumnOrHandle_UsesEmptyStrings()
    {
        ImportMessage message = ImportMessage.Create(ImportMessageCodes.PriceInvalid, 4, 5, null, "Whole record.");
        ImportPlanRow row = CreateRow(4, 5, null, null, message);

        CsvTable table = ImportReportBuilder.Build(CreatePlan(row));

        IReadOnlyList<string> record = Assert.Single(table.Records);
        Assert.Equal(string.Empty, record[2]);
        Assert.Equal(string.Empty, record[3]);
        Assert.Equal(string.Empty, record[6]);
    }

    private static ImportPlan CreatePlan(params ImportPlanRow[] rows)
    {
        return new ImportPlan(
            rows,
            [],
            new Dictionary<ImportRowOutcome, int>(),
            new Dictionary<ImportSeverity, int>(),
            0,
            0,
            0,
            []);
    }

    private static ImportPlanRow CreateRow(
        int recordNumber,
        int lineNumber,
        string? handle,
        string? sku,
        params ImportMessage[] messages)
    {
        return new ImportPlanRow(
            recordNumber,
            lineNumber,
            handle,
            sku,
            ImportRowOutcome.Error,
            null,
            null,
            null,
            null,
            null,
            ProductDisposition.NotApplicable,
            [],
            [],
            "shopify:product:" + handle,
            null,
            false,
            messages);
    }
}
