using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;

namespace UnitTests.CatalogImport.Support;

public sealed class InMemoryImportCatalogTests
{
    private const string Platform = "Shopify";
    private static readonly ImportOptions s_options = new(Platform, "main", "each");
    private static readonly Guid s_productId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_variantId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Apply_SelectedCreateRows_CreatesDraftProductPerHandleAndVariantPerRow()
    {
        ImportCandidates candidates = Candidates(
            Product("tray", "Tray", "Bread Board", Variant("tray", 1, "SKU-1", 10m), Variant("tray", 2, "SKU-2", 12m, "large")),
            Product("mug", "Mug", "Cup", Variant("mug", 3, "SKU-3", null)));
        ImportDecisions decisions = Decisions(new Dictionary<string, TrackingMode>
        {
            ["bread board"] = TrackingMode.Serialized,
            ["cup"] = TrackingMode.Quantity,
        });
        InMemoryImportCatalog catalog = InMemoryImportCatalog.FromFacts(Platform, EmptyFacts());
        ImportPlan plan = ImportPlanner.Plan(candidates, catalog.ToFacts(), s_options, decisions);

        ImportApplyCounts counts = catalog.Apply(plan, candidates, decisions, ImportSelection.Resolve(plan, decisions), "each");

        Assert.Equal(new ImportApplyCounts(2, 3, 0, 0, 5, 5), counts);
        Assert.Equal(2, catalog.Products.Count);
        Assert.All(catalog.Products, product =>
        {
            Assert.Equal(PublicationState.Draft, product.PublicationState);
            Assert.Null(product.InternalNotes);
            Assert.False(product.IsArchived);
        });
        Assert.Equal(3, catalog.Variants.Count);
        Assert.Equal(TrackingMode.Serialized, catalog.Variants.Single(variant => variant.Sku == "SKU-2").TrackingMode);
        Assert.Equal(TrackingMode.Quantity, catalog.Variants.Single(variant => variant.Sku == "SKU-3").TrackingMode);
        Assert.All(catalog.Variants, variant => Assert.Equal("each", variant.UnitOfMeasure));
        AssertEveryRecordHasOneMatchingMappingAndReference(catalog);
    }

    [Fact]
    public void Apply_UnselectedCreateRow_LeavesThatRowOutOfTheModel()
    {
        ImportCandidates candidates = Candidates(
            Product("tray", "Tray", "Bread Board", Variant("tray", 1, "SKU-1", 10m)),
            Product("mug", "Mug", "Cup", Variant("mug", 2, "SKU-2", 5m)));
        ImportDecisions decisions = Decisions(
            new Dictionary<string, TrackingMode> { ["bread board"] = TrackingMode.Serialized, ["cup"] = TrackingMode.Quantity },
            overrides: new Dictionary<int, bool> { [2] = false });
        InMemoryImportCatalog catalog = InMemoryImportCatalog.FromFacts(Platform, EmptyFacts());
        ImportPlan plan = ImportPlanner.Plan(candidates, catalog.ToFacts(), s_options, decisions);

        ImportApplyCounts counts = catalog.Apply(plan, candidates, decisions, ImportSelection.Resolve(plan, decisions), "each");

        Assert.Equal(1, counts.ProductsCreated);
        Assert.Equal("SKU-1", Assert.Single(catalog.Variants).Sku);
        Assert.Equal("Tray", Assert.Single(catalog.Products).Name);
    }

    [Fact]
    public void Apply_CreateRowWithoutConfirmedType_ThrowsAndLeavesModelUnchanged()
    {
        ImportCandidates candidates = Candidates(Product("tray", "Tray", "Bread Board", Variant("tray", 1, "SKU-1", 10m)));
        ImportDecisions decisions = Decisions(new Dictionary<string, TrackingMode>());
        InMemoryImportCatalog catalog = InMemoryImportCatalog.FromFacts(Platform, EmptyFacts());
        ImportPlan plan = ImportPlanner.Plan(candidates, catalog.ToFacts(), s_options, decisions);

        Assert.Throws<ImportApplyException>(() => catalog.Apply(plan, candidates, decisions, ImportSelection.Resolve(plan, decisions), "each"));

        Assert.Empty(catalog.Products);
        Assert.Empty(catalog.Variants);
    }

    [Fact]
    public void Apply_UpdateRow_ChangesOnlyChannelOwnedFields()
    {
        ImportCandidates candidates = Candidates(Product("tray", "Tray", "Plate", Variant("tray", 1, "SKU-1", 12.5m, barcode: "0123")));
        ImportDecisions decisions = Decisions(new Dictionary<string, TrackingMode>(), overrides: new Dictionary<int, bool> { [1] = true });
        InMemoryImportCatalog catalog = InMemoryImportCatalog.FromFacts(Platform, MappedFacts(price: 4m));
        ModelProduct productBefore = Assert.Single(catalog.Products);
        ModelVariant variantBefore = Assert.Single(catalog.Variants);
        ImportPlan plan = ImportPlanner.Plan(candidates, catalog.ToFacts(), s_options, decisions);

        ImportApplyCounts counts = catalog.Apply(plan, candidates, decisions, ImportSelection.Resolve(plan, decisions), "each");

        Assert.Equal(0, counts.ProductsCreated);
        Assert.Equal(0, counts.VariantsCreated);
        Assert.Equal(1, counts.VariantsUpdated);
        Assert.Equal(productBefore, Assert.Single(catalog.Products));
        ModelVariant variantAfter = Assert.Single(catalog.Variants);
        Assert.Equal(12.5m, variantAfter.RetailPrice);
        Assert.Equal("0123", variantAfter.Barcode);
        Assert.Equal(variantBefore with { RetailPrice = 12.5m, Barcode = "0123" }, variantAfter);
    }

    [Fact]
    public void Apply_UpdateRowOfProductName_ChangesNameAndKeepsInternalFields()
    {
        ImportCandidates candidates = Candidates(Product("tray", "New Tray", "Plate", Variant("tray", 1, "SKU-1", 4m)));
        ImportDecisions decisions = Decisions(new Dictionary<string, TrackingMode>(), overrides: new Dictionary<int, bool> { [1] = true });
        InMemoryImportCatalog catalog = InMemoryImportCatalog.FromFacts(Platform, MappedFacts(price: 4m));
        ModelProduct before = Assert.Single(catalog.Products);
        ImportPlan plan = ImportPlanner.Plan(candidates, catalog.ToFacts(), s_options, decisions);

        ImportApplyCounts counts = catalog.Apply(plan, candidates, decisions, ImportSelection.Resolve(plan, decisions), "each");

        Assert.Equal(1, counts.ProductsUpdated);
        Assert.Equal(before with { Name = "New Tray" }, Assert.Single(catalog.Products));
    }

    [Fact]
    public void Apply_UpdateRowMissingReferences_AddsThemAndKeepsExistingReferences()
    {
        ImportCandidates candidates = Candidates(Product("tray", "Tray", "Plate", Variant("tray", 1, "SKU-1", 12.5m)));
        ImportDecisions decisions = Decisions(new Dictionary<string, TrackingMode>(), overrides: new Dictionary<int, bool> { [1] = true });
        ExistingExternalRefFact otherReference = new("v:other", "ProductVariant", Guid.NewGuid());
        ImportCatalogFacts facts = MappedFacts(price: 4m, refs: [otherReference]);
        InMemoryImportCatalog catalog = InMemoryImportCatalog.FromFacts(Platform, facts);
        ImportPlan plan = ImportPlanner.Plan(candidates, catalog.ToFacts(), s_options, decisions);

        ImportApplyCounts counts = catalog.Apply(plan, candidates, decisions, ImportSelection.Resolve(plan, decisions), "each");

        Assert.Contains(catalog.ExternalRefs, reference => reference.ExternalId == "v:other" && reference.OwnerId == otherReference.OwnerId);
        Assert.Contains(catalog.ExternalRefs, reference => reference.ExternalId == "p:tray" && reference.OwnerId == s_productId);
        Assert.Contains(catalog.ExternalRefs, reference => reference.ExternalId == "v:tray|||" && reference.OwnerId == s_variantId);
        Assert.Equal(2, counts.ExternalRefsCreated);
        Assert.Equal(1, counts.MappingsCreated);
    }

    [Fact]
    public void Apply_AcceptedSuggestion_CreatesMappingAndReferenceWithTheSameKey()
    {
        ImportCandidates candidates = Candidates(Product("tray", "Tray", "Plate", Variant("tray", 1, "SKU-1", 12.5m)));
        ImportDecisions decisions = Decisions(
            new Dictionary<string, TrackingMode>(),
            accepted: [1],
            overrides: new Dictionary<int, bool> { [1] = true });
        ImportCatalogFacts facts = new(
            [new ExistingProductFact(s_productId, "Tray", "Plate", null, false)],
            [new ExistingVariantFact(s_variantId, s_productId, "SKU-1", null, 4m, false)],
            [],
            []);
        InMemoryImportCatalog catalog = InMemoryImportCatalog.FromFacts(Platform, facts);
        ImportPlan plan = ImportPlanner.Plan(candidates, catalog.ToFacts(), s_options, decisions);

        catalog.Apply(plan, candidates, decisions, ImportSelection.Resolve(plan, decisions), "each");

        Assert.Contains(catalog.Mappings, mapping => mapping.ExternalKey == "v:tray|||" && mapping.InternalId == s_variantId);
        Assert.Contains(catalog.ExternalRefs, reference => reference.ExternalId == "v:tray|||" && reference.OwnerId == s_variantId && reference.Platform == Platform);
        Assert.Single(catalog.Variants);
        Assert.Single(catalog.Products);
    }

    [Fact]
    public void Apply_SkuTakenAfterPlanning_ThrowsAndLeavesModelUnchanged()
    {
        ImportCandidates candidates = Candidates(
            Product("tray", "Tray", "Bread Board", Variant("tray", 1, "SKU-1", 10m), Variant("tray", 2, "SKU-2", 12m, "large")));
        ImportDecisions decisions = Decisions(new Dictionary<string, TrackingMode> { ["bread board"] = TrackingMode.Serialized });
        InMemoryImportCatalog planned = InMemoryImportCatalog.FromFacts(Platform, EmptyFacts());
        ImportPlan plan = ImportPlanner.Plan(candidates, planned.ToFacts(), s_options, decisions);
        ModelProduct otherProduct = new(Guid.NewGuid(), "Other", null, null, null, PublicationState.Draft, false);
        ModelVariant taken = new(Guid.NewGuid(), otherProduct.ProductId, "sku-2", null, null, null, TrackingMode.Quantity, "each", null, false);
        InMemoryImportCatalog catalog = new(Platform, [otherProduct], [taken], [], []);

        ImportApplyException exception = Assert.Throws<ImportApplyException>(
            () => catalog.Apply(plan, candidates, decisions, ImportSelection.Resolve(plan, decisions), "each"));

        Assert.Contains("SKU", exception.Message, StringComparison.Ordinal);
        Assert.Equal(otherProduct, Assert.Single(catalog.Products));
        Assert.Equal(taken, Assert.Single(catalog.Variants));
        Assert.Empty(catalog.Mappings);
        Assert.Empty(catalog.ExternalRefs);
    }

    [Fact]
    public void Apply_ThenPlanSameFileAgain_ProducesNoCreateOrUpdateRows()
    {
        ImportCandidates candidates = Candidates(
            Product("tray", "Tray", "Plate", Variant("tray", 1, "SKU-1", 12.5m)),
            Product("mug", "Mug", "Cup", Variant("mug", 2, "SKU-2", 5m)));
        ImportDecisions decisions = Decisions(
            new Dictionary<string, TrackingMode> { ["cup"] = TrackingMode.Quantity },
            overrides: new Dictionary<int, bool> { [1] = true });
        InMemoryImportCatalog catalog = InMemoryImportCatalog.FromFacts(Platform, MappedFacts(price: 4m));
        ImportPlan first = ImportPlanner.Plan(candidates, catalog.ToFacts(), s_options, decisions);
        Assert.Contains(first.Rows, row => row.Outcome == ImportRowOutcome.Update);
        Assert.Contains(first.Rows, row => row.Outcome == ImportRowOutcome.Create);

        catalog.Apply(first, candidates, decisions, ImportSelection.Resolve(first, decisions), "each");
        ImportPlan second = ImportPlanner.Plan(candidates, catalog.ToFacts(), s_options, decisions);

        Assert.DoesNotContain(second.Rows, row => row.Outcome is ImportRowOutcome.Create or ImportRowOutcome.Update);
    }

    private static void AssertEveryRecordHasOneMatchingMappingAndReference(InMemoryImportCatalog catalog)
    {
        foreach (Guid productId in catalog.Products.Select(product => product.ProductId))
        {
            AssertOneLink(catalog, InMemoryImportCatalog.ProductOwnerType, productId);
        }

        foreach (Guid variantId in catalog.Variants.Select(variant => variant.VariantId))
        {
            AssertOneLink(catalog, InMemoryImportCatalog.VariantOwnerType, variantId);
        }

        Assert.Equal(catalog.Mappings.Count, catalog.ExternalRefs.Count);
    }

    private static void AssertOneLink(InMemoryImportCatalog catalog, string ownerType, Guid ownerId)
    {
        ModelMapping mapping = Assert.Single(catalog.Mappings, candidate => candidate.OwnerType == ownerType && candidate.InternalId == ownerId);
        ModelExternalRef reference = Assert.Single(catalog.ExternalRefs, candidate => candidate.OwnerType == ownerType && candidate.OwnerId == ownerId);
        Assert.Equal(mapping.ExternalKey, reference.ExternalId);
        Assert.Equal(Platform, reference.Platform);
    }

    private static ImportCatalogFacts EmptyFacts()
    {
        return new ImportCatalogFacts([], [], [], []);
    }

    private static ImportCatalogFacts MappedFacts(decimal? price, IReadOnlyList<ExistingExternalRefFact>? refs = null)
    {
        return new ImportCatalogFacts(
            [new ExistingProductFact(s_productId, "Tray", "Plate", null, false)],
            [new ExistingVariantFact(s_variantId, s_productId, "SKU-1", null, price, false)],
            [new ExistingMappingFact("v:tray|||", "ProductVariant", s_variantId)],
            refs ?? []);
    }

    private static ImportDecisions Decisions(
        IReadOnlyDictionary<string, TrackingMode> typeTracking,
        int[]? accepted = null,
        IReadOnlyDictionary<int, bool>? overrides = null)
    {
        return new ImportDecisions(
            false,
            typeTracking,
            new HashSet<int>(accepted ?? []),
            new HashSet<int>(),
            overrides ?? new Dictionary<int, bool>());
    }

    private static VariantCandidate Variant(string handle, int recordNumber, string sku, decimal? price, string? option = null, string? barcode = null)
    {
        return new VariantCandidate(
            recordNumber,
            recordNumber + 1,
            sku,
            barcode,
            price,
            option is null ? [] : [option],
            option,
            ImportKeyBuilder.VariantKey(handle, option is null ? [] : [option]),
            []);
    }

    private static ProductCandidate Product(string handle, string title, string? type, params VariantCandidate[] variants)
    {
        return new ProductCandidate(
            handle,
            ImportKeyBuilder.ProductKey(handle),
            title,
            null,
            type,
            "active",
            false,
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
