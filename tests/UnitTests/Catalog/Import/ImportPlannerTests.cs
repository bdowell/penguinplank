using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class ImportPlannerTests
{
    private static readonly ImportOptions s_options = new("Shopify", "main", "each");
    private static readonly Guid s_productId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_variantId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Plan_NoMappingNoSkuMatch_CreatesAndBuildsTypeTable()
    {
        ImportCandidates candidates = Candidates(
            Product("tray", "Tray", "Bread Board", Variant(1, "SKU-1"), Variant(2, "SKU-2", options: ["large"])),
            Product("mug", "Mug", null, Variant(3, "SKU-3")));

        ImportPlan plan = ImportPlanner.Plan(candidates, EmptyFacts(), s_options, Decisions());

        Assert.All(plan.Rows, row => Assert.Equal(ImportRowOutcome.Create, row.Outcome));
        Assert.All(plan.Rows, row => Assert.Equal(ProductDispositionKind.CreateNew, row.ProductDisposition.Kind));
        Assert.Equal(3, plan.OutcomeCounts[ImportRowOutcome.Create]);
        Assert.Equal(2, plan.TypeTable.Count);
        TypeTrackingRow board = plan.TypeTable[0];
        Assert.Equal("bread board", board.TypeKey);
        Assert.Equal(2, board.VariantCount);
        Assert.Equal(TrackingMode.Serialized, board.Suggested);
        Assert.Equal(TypeTrackingSuggestion.NoTypeLabel, plan.TypeTable[1].TypeKey);
        Assert.Equal(TrackingMode.Quantity, plan.TypeTable[1].Suggested);
    }

    [Fact]
    public void Plan_ParserEmptyImageOnlyRecords_AreErrorOrSkippedWithCatalogCodes()
    {
        ImportCandidates candidates = new(
            [],
            [
                Disposition(1, RecordDispositionKind.ParseError),
                Disposition(2, RecordDispositionKind.Empty),
                Disposition(3, RecordDispositionKind.ImageOnly),
            ],
            ["Cost per item"],
            1);

        ImportPlan plan = ImportPlanner.Plan(candidates, EmptyFacts(), s_options, Decisions());

        Assert.Equal(ImportRowOutcome.Error, plan.Rows[0].Outcome);
        Assert.Equal(ImportMessageCodes.CsvRecordInvalid, plan.Rows[0].Messages[0].Code);
        Assert.Equal(ImportRowOutcome.Skipped, plan.Rows[1].Outcome);
        Assert.Equal(ImportMessageCodes.CsvRecordEmpty, plan.Rows[1].Messages[0].Code);
        Assert.Equal(ImportMessageCodes.ImageOnlyRecord, plan.Rows[2].Messages[0].Code);
        Assert.Equal(1, plan.ImageOnlyRecords);
        Assert.Equal("Cost per item", Assert.Single(plan.NotImportedColumns));
        Assert.Equal(1, plan.SeverityCounts[ImportSeverity.Error]);
        Assert.Equal(2, plan.SeverityCounts[ImportSeverity.Info]);
    }

    [Theory]
    [InlineData(false, ImportRowOutcome.Skipped, 1, 2)]
    [InlineData(true, ImportRowOutcome.Create, 0, 0)]
    public void Plan_ArchivedHandle_SkippedUnlessIncluded(bool includeArchived, ImportRowOutcome expected, int handles, int records)
    {
        ImportCandidates candidates = Candidates(Product("old", "Old", null, [Variant(1, "A"), Variant(2, "B", options: ["b"])], archived: true));

        ImportPlan plan = ImportPlanner.Plan(candidates, EmptyFacts(), s_options, Decisions(includeArchived));

        Assert.All(plan.Rows, row => Assert.Equal(expected, row.Outcome));
        Assert.Equal(handles, plan.SkippedArchivedHandles);
        Assert.Equal(records, plan.SkippedArchivedRecords);
        if (!includeArchived)
        {
            Assert.All(plan.Rows, row => Assert.Equal(ImportMessageCodes.ArchivedHandleSkipped, Assert.Single(row.Messages).Code));
        }
    }

    [Fact]
    public void Plan_MapperError_StaysErrorAndKeepsMapperMessages()
    {
        VariantCandidate bad = Variant(1, "A") with
        {
            Messages = [ImportMessage.Create(ImportMessageCodes.PriceInvalid, 1, 2, "Variant Price", "bad")],
        };

        ImportPlan plan = ImportPlanner.Plan(Candidates(Product("tray", "Tray", null, bad)), EmptyFacts(), s_options, Decisions());

        Assert.Equal(ImportRowOutcome.Error, plan.Rows[0].Outcome);
        Assert.Equal(ImportMessageCodes.PriceInvalid, Assert.Single(plan.Rows[0].Messages).Code);
    }

    [Fact]
    public void Plan_KeyOverLimit_IsError()
    {
        VariantCandidate longKey = Variant(1, "A") with { ExternalKey = "v:" + new string('x', ImportKeyBuilder.MaxLength) };

        ImportPlan plan = ImportPlanner.Plan(Candidates(Product("tray", "Tray", null, longKey)), EmptyFacts(), s_options, Decisions());

        Assert.Equal(ImportRowOutcome.Error, plan.Rows[0].Outcome);
        Assert.Equal(ImportMessageCodes.ExternalKeyTooLong, plan.Rows[0].Messages[^1].Code);
    }

    [Fact]
    public void Plan_MappedVariantWithEqualValues_IsUnchanged()
    {
        ImportCatalogFacts facts = MappedFacts(price: 12.5m, barcode: "0123");
        VariantCandidate variant = Variant(1, "SKU-1", price: 12.50m, barcode: "0123");

        ImportPlan plan = ImportPlanner.Plan(Candidates(Product("tray", "Tray", "Plate", variant)), facts, s_options, Decisions());

        ImportPlanRow row = plan.Rows[0];
        Assert.Equal(ImportRowOutcome.Unchanged, row.Outcome);
        Assert.Equal(s_variantId, row.MatchedVariantId);
        Assert.Equal(s_productId, row.MatchedProductId);
        Assert.Equal(ProductDispositionKind.UseExisting, row.ProductDisposition.Kind);
        Assert.Empty(row.VariantDiffs);
        Assert.Empty(row.ProductDiffs);
    }

    [Fact]
    public void Plan_MappedVariantWithDifferences_ListsOnlyChannelOwnedDiffsAndIgnoresAbsentValues()
    {
        ImportCatalogFacts facts = MappedFacts(price: 10m, barcode: "old");
        VariantCandidate variant = Variant(1, "SKU-1", price: 12m, barcode: null);
        ProductCandidate product = Product("tray", "New Name", "Plate", variant) with { Description = null };

        ImportPlan plan = ImportPlanner.Plan(Candidates(product), facts, s_options, Decisions());

        ImportPlanRow row = plan.Rows[0];
        Assert.Equal(ImportRowOutcome.Update, row.Outcome);
        FieldDiff price = Assert.Single(row.VariantDiffs);
        Assert.Equal("RetailPrice", price.Field);
        Assert.Equal("10.00", price.Before);
        Assert.Equal("12.00", price.After);
        Assert.Equal("Name", Assert.Single(row.ProductDiffs).Field);
    }

    [Fact]
    public void Plan_SameSkuUnmapped_PendingDeclinedAcceptedFollowDecision()
    {
        ImportCatalogFacts facts = new(
            [new ExistingProductFact(s_productId, "Tray", "Plate", null, false)],
            [new ExistingVariantFact(s_variantId, s_productId, "sku-1", null, 5m, false)],
            [],
            []);
        ImportCandidates candidates = Candidates(Product("tray", "Tray", "Plate", Variant(1, "SKU-1")));

        ImportPlan pending = ImportPlanner.Plan(candidates, facts, s_options, Decisions());
        ImportPlan declined = ImportPlanner.Plan(candidates, facts, s_options, Decisions(declined: [1]));
        ImportPlan accepted = ImportPlanner.Plan(candidates, facts, s_options, Decisions(accepted: [1]));

        Assert.Equal(ImportRowOutcome.Skipped, pending.Rows[0].Outcome);
        Assert.Equal(ImportMessageCodes.SkuSuggestionPending, pending.Rows[0].Messages[^1].Code);
        Assert.Equal(s_variantId, pending.Rows[0].Suggestion?.VariantId);
        Assert.Equal(ImportMessageCodes.SkuSuggestionDeclined, declined.Rows[0].Messages[^1].Code);
        Assert.Equal(ImportRowOutcome.Skipped, declined.Rows[0].Outcome);
        Assert.Equal(s_variantId, accepted.Rows[0].MatchedVariantId);
        Assert.True(accepted.Rows[0].NeedsExternalRef);
        Assert.NotEqual(ImportRowOutcome.Skipped, accepted.Rows[0].Outcome);
    }

    [Fact]
    public void Plan_SkuOfVariantMappedToOtherKey_IsError()
    {
        ImportCatalogFacts facts = new(
            [new ExistingProductFact(s_productId, "Tray", null, null, false)],
            [new ExistingVariantFact(s_variantId, s_productId, "SKU-1", null, null, false)],
            [new ExistingMappingFact("v:other|||", "ProductVariant", s_variantId)],
            []);

        ImportPlan plan = ImportPlanner.Plan(Candidates(Product("tray", "Tray", null, Variant(1, "SKU-1"))), facts, s_options, Decisions());

        Assert.Equal(ImportRowOutcome.Error, plan.Rows[0].Outcome);
        Assert.Equal(ImportMessageCodes.SkuMappedToOtherKey, plan.Rows[0].Messages[^1].Code);
    }

    [Fact]
    public void Plan_HandleMatchesTwoProducts_MarksRowsAsError()
    {
        Guid otherProduct = Guid.NewGuid();
        Guid otherVariant = Guid.NewGuid();
        ImportCatalogFacts facts = new(
            [new ExistingProductFact(s_productId, "A", null, null, false), new ExistingProductFact(otherProduct, "B", null, null, false)],
            [new ExistingVariantFact(s_variantId, s_productId, "S1", null, null, false), new ExistingVariantFact(otherVariant, otherProduct, "S2", null, null, false)],
            [new ExistingMappingFact("v:tray|a||", "ProductVariant", s_variantId), new ExistingMappingFact("v:tray|b||", "ProductVariant", otherVariant)],
            []);
        ImportCandidates candidates = Candidates(Product("tray", "Tray", null, Variant(1, "S1", key: "v:tray|a||"), Variant(2, "S2", key: "v:tray|b||")));

        ImportPlan plan = ImportPlanner.Plan(candidates, facts, s_options, Decisions());

        Assert.All(plan.Rows, row => Assert.Equal(ImportMessageCodes.HandleSpansProducts, row.Messages[^1].Code));
        Assert.All(plan.Rows, row => Assert.Equal(ImportRowOutcome.Error, row.Outcome));
    }

    [Fact]
    public void Plan_MatchedRecordArchived_IsSkippedWithWarning()
    {
        ImportCatalogFacts facts = new(
            [new ExistingProductFact(s_productId, "Tray", null, null, true)],
            [new ExistingVariantFact(s_variantId, s_productId, "SKU-1", null, null, false)],
            [new ExistingMappingFact("v:tray|||", "ProductVariant", s_variantId)],
            []);

        ImportPlan plan = ImportPlanner.Plan(Candidates(Product("tray", "Tray", null, Variant(1, "SKU-1"))), facts, s_options, Decisions());

        Assert.Equal(ImportRowOutcome.Skipped, plan.Rows[0].Outcome);
        Assert.Equal(ImportMessageCodes.MatchedRecordArchived, plan.Rows[0].Messages[^1].Code);
    }

    [Fact]
    public void Plan_DuplicateBarcodeInFileOrCatalog_IsErrorOnEachRow()
    {
        ImportCatalogFacts facts = new(
            [new ExistingProductFact(s_productId, "Old", null, null, false)],
            [new ExistingVariantFact(s_variantId, s_productId, "OLD", null, null, false) with { Barcode = "999" }],
            [],
            []);
        ImportCandidates candidates = Candidates(Product(
            "tray",
            "Tray",
            null,
            Variant(1, "A", barcode: "111"),
            Variant(2, "B", barcode: "111", options: ["b"]),
            Variant(3, "C", barcode: "999", options: ["c"]),
            Variant(4, "D", barcode: "222", options: ["d"])));

        ImportPlan plan = ImportPlanner.Plan(candidates, facts, s_options, Decisions());

        Assert.All(plan.Rows.Take(3), row => Assert.Equal(ImportRowOutcome.Error, row.Outcome));
        Assert.Equal(ImportRowOutcome.Create, plan.Rows[3].Outcome);
        Assert.Equal(ImportMessageCodes.BarcodeDuplicate, plan.Rows[0].Messages[^1].Code);
    }

    [Fact]
    public void Plan_ExternalReferenceStates_ProduceWarningsAndDivergenceError()
    {
        ExistingMappingFact mapping = new("v:tray|||", "ProductVariant", s_variantId);
        ImportCandidates candidates = Candidates(Product("tray", "Tray", null, Variant(1, "SKU-1")));

        ImportPlan missing = ImportPlanner.Plan(candidates, MappedFacts(), s_options, Decisions());
        ImportPlan differs = ImportPlanner.Plan(
            candidates,
            MappedFacts(refs: [new ExistingExternalRefFact("v:other", "ProductVariant", s_variantId)]),
            s_options,
            Decisions());
        ImportPlan diverges = ImportPlanner.Plan(
            candidates,
            MappedFacts(refs: [new ExistingExternalRefFact("v:tray|||", "ProductVariant", Guid.NewGuid())]),
            s_options,
            Decisions());
        ImportPlan consistent = ImportPlanner.Plan(
            candidates,
            MappedFacts(refs: [new ExistingExternalRefFact(mapping.ExternalId, "ProductVariant", s_variantId)]),
            s_options,
            Decisions());

        Assert.Contains(missing.Rows[0].Messages, message => message.Code == ImportMessageCodes.ExternalRefMissing);
        Assert.True(missing.Rows[0].NeedsExternalRef);
        Assert.Contains(differs.Rows[0].Messages, message => message.Code == ImportMessageCodes.ExternalRefKeyDiffers);
        Assert.False(differs.Rows[0].NeedsExternalRef);
        Assert.Equal(ImportRowOutcome.Error, diverges.Rows[0].Outcome);
        Assert.Equal(ImportMessageCodes.ExternalRefDiverges, diverges.Rows[0].Messages[^1].Code);
        Assert.DoesNotContain(consistent.Rows[0].Messages, message => message.Severity != ImportSeverity.Info);
    }

    [Fact]
    public void Plan_TitleEqualsExistingProductName_DoesNotMatch()
    {
        ImportCatalogFacts facts = new(
            [new ExistingProductFact(s_productId, "Tray", "Plate", null, false)],
            [new ExistingVariantFact(s_variantId, s_productId, "OTHER-SKU", null, null, false)],
            [],
            []);

        ImportPlan plan = ImportPlanner.Plan(Candidates(Product("tray", "Tray", "Plate", Variant(1, "SKU-1"))), facts, s_options, Decisions());

        ImportPlanRow row = plan.Rows[0];
        Assert.Equal(ImportRowOutcome.Create, row.Outcome);
        Assert.Null(row.MatchedVariantId);
        Assert.Equal(ProductDispositionKind.CreateNew, row.ProductDisposition.Kind);
        Assert.Null(row.Suggestion);
    }

    [Fact]
    public void Plan_EarlierApplyMessage_IsAttachedToFirstRowAndCounted()
    {
        ImportMessage info = ImportMessage.Create(ImportMessageCodes.AlreadyAppliedFile, 1, 2, null, "Applied on 2025-01-01.");

        ImportPlan plan = ImportPlanner.Plan(
            Candidates(Product("tray", "Tray", null, Variant(1, "A"))),
            EmptyFacts(),
            s_options,
            Decisions(),
            info);

        Assert.Contains(info, plan.Rows[0].Messages);
        Assert.Equal(1, plan.SeverityCounts[ImportSeverity.Info]);
    }

    [Fact]
    public void Plan_SameInputsTwice_ProducesEqualPlans()
    {
        ImportCandidates candidates = Candidates(Product("tray", "Tray", "Plate", Variant(1, "SKU-1", price: 3m)));
        ImportCatalogFacts facts = MappedFacts(price: 4m);

        ImportPlan first = ImportPlanner.Plan(candidates, facts, s_options, Decisions());
        ImportPlan second = ImportPlanner.Plan(candidates, facts, s_options, Decisions());

        Assert.Equal(first.Rows.Select(row => row.Outcome), second.Rows.Select(row => row.Outcome));
        Assert.Equal(first.Rows.SelectMany(row => row.VariantDiffs), second.Rows.SelectMany(row => row.VariantDiffs));
        Assert.Equal(first.Rows.SelectMany(row => row.Messages), second.Rows.SelectMany(row => row.Messages));
        Assert.Equal(first.TypeTable, second.TypeTable);
        Assert.Equal(ImportRowOutcome.Update, first.Rows[0].Outcome);
    }

    private static ImportCatalogFacts EmptyFacts()
    {
        return new ImportCatalogFacts([], [], [], []);
    }

    private static ImportCatalogFacts MappedFacts(
        decimal? price = null,
        string? barcode = null,
        IReadOnlyList<ExistingExternalRefFact>? refs = null)
    {
        return new ImportCatalogFacts(
            [new ExistingProductFact(s_productId, "Tray", "Plate", null, false)],
            [new ExistingVariantFact(s_variantId, s_productId, "SKU-1", barcode, price, false)],
            [new ExistingMappingFact("v:tray|||", "ProductVariant", s_variantId)],
            refs ?? []);
    }

    private static ImportDecisions Decisions(
        bool includeArchived = false,
        int[]? accepted = null,
        int[]? declined = null)
    {
        return new ImportDecisions(
            includeArchived,
            new Dictionary<string, TrackingMode>(),
            new HashSet<int>(accepted ?? []),
            new HashSet<int>(declined ?? []),
            new Dictionary<int, bool>());
    }

    private static RecordDisposition Disposition(int recordNumber, RecordDispositionKind kind)
    {
        return new RecordDisposition(recordNumber, recordNumber + 1, kind, null, null, []);
    }

    private static VariantCandidate Variant(
        int recordNumber,
        string sku,
        decimal? price = null,
        string? barcode = null,
        string[]? options = null,
        string? key = null)
    {
        return new VariantCandidate(
            recordNumber,
            recordNumber + 1,
            sku,
            barcode,
            price,
            options ?? [],
            null,
            key ?? "v:tray|" + string.Join('|', (options ?? []).Concat(Enumerable.Repeat(string.Empty, 3)).Take(3)),
            []);
    }

    private static ProductCandidate Product(
        string handle,
        string title,
        string? type,
        params VariantCandidate[] variants)
    {
        return Product(handle, title, type, variants, archived: false);
    }

    private static ProductCandidate Product(
        string handle,
        string title,
        string? type,
        VariantCandidate[] variants,
        bool archived)
    {
        return new ProductCandidate(
            handle,
            "p:" + handle,
            title,
            null,
            type,
            archived ? "archived" : "active",
            archived,
            variants[0].RecordNumber,
            [],
            variants,
            []);
    }

    private static ImportCandidates Candidates(params ProductCandidate[] products)
    {
        List<RecordDisposition> records = products
            .SelectMany(product => product.Variants.Select(variant => new RecordDisposition(
                variant.RecordNumber,
                variant.LineNumber,
                RecordDispositionKind.Variant,
                product.Handle,
                variant.Sku,
                variant.Messages)))
            .OrderBy(record => record.RecordNumber)
            .ToList();
        return new ImportCandidates(products, records, [], 0);
    }
}
