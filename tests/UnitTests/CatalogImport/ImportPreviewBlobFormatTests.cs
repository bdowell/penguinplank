using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Infrastructure.Catalog.Import;

namespace UnitTests.CatalogImport;

public sealed class ImportPreviewBlobFormatTests
{
    [Fact]
    public void ReadContent_WrittenContent_ReturnsSameValuesIncludingLeadingZerosAndNonAscii()
    {
        var content = new ImportContent(
            ["Handle", "Variant Barcode", "Cost per item"],
            [true, true, false],
            [new CsvRecord(1, 2, ["caf\u00e9-board", "0012345"]), new CsvRecord(2, 3, [null, string.Empty])],
            [new CsvRecordError(3, 4, "BAD", "Bad record.")],
            [new CsvEmptyRecord(4, 5)]);

        ImportContent read = ImportPreviewBlobFormat.ReadContent(
            ImportPreviewBlobFormat.WriteContent(content),
            ImportPreviewBlobFormat.CurrentFormatVersion);

        Assert.Equal(content.Columns, read.Columns);
        Assert.Equal(content.IsRetained, read.IsRetained);
        Assert.Equal(content.Records[0].Values, read.Records[0].Values);
        Assert.Equal(content.Records[1].Values, read.Records[1].Values);
        Assert.Equal(content.RecordErrors, read.RecordErrors);
        Assert.Equal(content.EmptyRecords, read.EmptyRecords);
    }

    [Fact]
    public void ReadPlan_WrittenPlan_ReturnsSameRowsAndCounts()
    {
        var row = new ImportPlanRow(
            1,
            2,
            "walnut-board",
            "WB-1",
            ImportRowOutcome.Update,
            "board",
            "Large",
            Guid.NewGuid(),
            Guid.NewGuid(),
            new SkuSuggestion(Guid.NewGuid(), Guid.NewGuid(), "WB-1", "Walnut Board"),
            ProductDisposition.UseExisting(Guid.NewGuid()),
            [new FieldDiff("Name", "Old", "New")],
            [new FieldDiff("RetailPrice", "10.50", null)],
            "p:walnut-board",
            "v:walnut-board|large",
            true,
            [ImportMessage.Create(ImportMessageCodes.PriceInvalid, 1, 2, "Variant Price", "Price 'x' is not valid.")]);
        var plan = new ImportPlan(
            [row],
            [new TypeTrackingRow("board", "Board", 1, TrackingMode.Serialized)],
            new Dictionary<ImportRowOutcome, int> { [ImportRowOutcome.Update] = 1 },
            new Dictionary<ImportSeverity, int> { [ImportSeverity.Error] = 1 },
            1,
            2,
            3,
            ["Cost per item"]);

        ImportPlan read = ImportPreviewBlobFormat.ReadPlan(
            ImportPreviewBlobFormat.WritePlan(plan),
            ImportPreviewBlobFormat.CurrentFormatVersion);

        ImportPlanRow readRow = read.Rows.Single();
        Assert.Equal(row.Handle, readRow.Handle);
        Assert.Equal(row.Outcome, readRow.Outcome);
        Assert.Equal(row.MatchedVariantId, readRow.MatchedVariantId);
        Assert.Equal(row.Suggestion, readRow.Suggestion);
        Assert.Equal(row.ProductDisposition, readRow.ProductDisposition);
        Assert.Equal(row.ProductDiffs, readRow.ProductDiffs);
        Assert.Equal(row.VariantDiffs, readRow.VariantDiffs);
        Assert.Equal(row.Messages, readRow.Messages);
        Assert.Equal(plan.TypeTable, read.TypeTable);
        Assert.Equal(1, read.OutcomeCounts[ImportRowOutcome.Update]);
        Assert.Equal(1, read.SeverityCounts[ImportSeverity.Error]);
        Assert.Equal(plan.NotImportedColumns, read.NotImportedColumns);
    }

    [Fact]
    public void ReadDecisions_WrittenDecisions_ReturnsSameDecisions()
    {
        var decisions = new ImportDecisions(
            true,
            new Dictionary<string, TrackingMode> { ["boards"] = TrackingMode.Serialized },
            new HashSet<int> { 5, 2 },
            new HashSet<int> { 9 },
            new Dictionary<int, bool> { [3] = false });

        ImportDecisions read = ImportPreviewBlobFormat.ReadDecisions(ImportPreviewBlobFormat.WriteDecisions(decisions));

        Assert.True(read.IncludeArchived);
        Assert.Equal(TrackingMode.Serialized, read.TypeTracking["boards"]);
        Assert.True(read.AcceptedSuggestions.SetEquals(decisions.AcceptedSuggestions));
        Assert.True(read.DeclinedSuggestions.SetEquals(decisions.DeclinedSuggestions));
        Assert.False(read.SelectionOverrides[3]);
    }

    [Fact]
    public void ReadContent_UnsupportedFormatVersion_Throws()
    {
        byte[] blob = ImportPreviewBlobFormat.WriteContent(new ImportContent([], [], [], [], []));

        Assert.Throws<NotSupportedException>(() => ImportPreviewBlobFormat.ReadContent(blob, 99));
    }
}
