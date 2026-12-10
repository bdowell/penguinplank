using System.Globalization;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Decides the outcome of every file record of a catalog CSV import (catalog-csv-import requirements 4.9, 5.1,
/// 5.2, 5.7, 6.1 to 6.17, 7.3, 7.4, 11.4, 21.4 to 21.6). The planner is a pure function of its inputs: it performs
/// no I/O and reads no clock.
/// </summary>
/// <remarks>
/// <para>
/// Planning runs in two passes. The match pass applies the record-level rules (parser errors, empty and
/// image-only records, archived Handles, mapper errors, key length) and then matches each surviving variant by
/// mapping, SKU suggestion, or creation. The validate-and-diff pass applies the Handle and catalog level rules
/// (Handle spanning products, archived matches, duplicate barcodes, external reference consistency) and then
/// computes the field differences. A title is never used for matching.
/// </para>
/// <para>
/// A Create row, or a matched row, in a Handle that spans several existing products is marked as an Error because
/// its parent product cannot be determined. A duplicate barcode names the column but not the barcode value, because
/// requirement 5.4 limits the source values that a message may contain.
/// </para>
/// </remarks>
public static class ImportPlanner
{
    private const string ProductOwnerType = "Product";
    private const string VariantOwnerType = "ProductVariant";
    private const string BarcodeColumn = "Variant Barcodes";
    private const string SkuColumn = "Variant SKU";
    private const string NameField = "Name";
    private const string CategoryField = "Category";
    private const string PublicDescriptionField = "PublicDescription";
    private const string RetailPriceField = "RetailPrice";
    private const string BarcodeField = "Barcode";
    private const string PriceFormat = "0.00##";

    /// <summary>Plans one import.</summary>
    /// <param name="candidates">The mapper output.</param>
    /// <param name="facts">The current catalog facts, mappings, and external references.</param>
    /// <param name="options">The Owner's import options.</param>
    /// <param name="decisions">The Owner's decisions.</param>
    /// <param name="earlierApplyMessage">
    /// An optional Info message (requirement 7.15) that states the date of an earlier apply of the same file. It is
    /// attached to the first plan row and counted with the other messages.
    /// </param>
    /// <returns>The plan, with one row per file record in file order.</returns>
    public static ImportPlan Plan(
        ImportCandidates candidates,
        ImportCatalogFacts facts,
        ImportOptions options,
        ImportDecisions decisions,
        ImportMessage? earlierApplyMessage = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(decisions);

        CatalogIndex catalog = new(facts);
        Dictionary<int, (ProductCandidate Product, VariantCandidate Variant)> variantsByRecord = IndexVariants(candidates);
        Dictionary<string, ProductCandidate> productsByHandle = IndexProducts(candidates);

        List<RowState> states = candidates.Records
            .Select(record => MatchRecord(record, productsByHandle, variantsByRecord, catalog, decisions))
            .ToList();

        ValidateAndDiff(states, catalog);

        List<ImportPlanRow> rows = states.Select(ToPlanRow).ToList();
        if (earlierApplyMessage is not null && rows.Count > 0)
        {
            rows[0] = rows[0] with { Messages = [.. rows[0].Messages, earlierApplyMessage] };
        }

        return new ImportPlan(
            rows,
            BuildTypeTable(rows),
            CountOutcomes(rows),
            CountSeverities(rows),
            states.Where(state => state.IsArchivedSkip).Select(state => state.PlannedProduct.Handle).Distinct(StringComparer.Ordinal).Count(),
            states.Count(state => state.IsArchivedSkip),
            candidates.ImageOnlyRecordCount,
            candidates.NotImportedColumns);
    }

    private static Dictionary<int, (ProductCandidate Product, VariantCandidate Variant)> IndexVariants(ImportCandidates candidates)
    {
        Dictionary<int, (ProductCandidate Product, VariantCandidate Variant)> index = [];
        foreach (ProductCandidate product in candidates.Products)
        {
            foreach (VariantCandidate variant in product.Variants)
            {
                index.TryAdd(variant.RecordNumber, (product, variant));
            }
        }

        return index;
    }

    private static Dictionary<string, ProductCandidate> IndexProducts(ImportCandidates candidates)
    {
        Dictionary<string, ProductCandidate> index = new(StringComparer.Ordinal);
        foreach (ProductCandidate product in candidates.Products)
        {
            index.TryAdd(ImportKeyBuilder.Normalize(product.Handle), product);
        }

        return index;
    }

    // ---- Pass 1: record-level rules and matching (planner rules 1 to 10) ----

    private static RowState MatchRecord(
        RecordDisposition disposition,
        Dictionary<string, ProductCandidate> productsByHandle,
        Dictionary<int, (ProductCandidate Product, VariantCandidate Variant)> variantsByRecord,
        CatalogIndex catalog,
        ImportDecisions decisions)
    {
        RowState state = new(disposition);

        switch (disposition.Kind)
        {
            case RecordDispositionKind.ParseError:
                return Terminate(state, ImportRowOutcome.Error, ImportMessageCodes.CsvRecordInvalid, "The record could not be read from the file.");
            case RecordDispositionKind.Empty:
                return Terminate(state, ImportRowOutcome.Skipped, ImportMessageCodes.CsvRecordEmpty, "The record has only empty fields.");
            case RecordDispositionKind.ImageOnly:
                return Terminate(state, ImportRowOutcome.Skipped, ImportMessageCodes.ImageOnlyRecord, "The record carries only image columns and is skipped.");
        }

        ProductCandidate? product = null;
        VariantCandidate? variant = null;
        if (variantsByRecord.TryGetValue(disposition.RecordNumber, out (ProductCandidate Product, VariantCandidate Variant) found))
        {
            product = found.Product;
            variant = found.Variant;
        }
        else if (disposition.Handle is not null)
        {
            productsByHandle.TryGetValue(ImportKeyBuilder.Normalize(disposition.Handle), out product);
        }

        state.Product = product;
        state.Variant = variant;

        if (product is { IsArchived: true } && !decisions.IncludeArchived)
        {
            state.IsArchivedSkip = true;
            state.Outcome = ImportRowOutcome.Skipped;
            AddMessage(state, ImportMessageCodes.ArchivedHandleSkipped, null, "The Handle is archived in Shopify and archived products are not included.");
            return state;
        }

        if (variant is null)
        {
            return Terminate(state, ImportRowOutcome.Error, ImportMessageCodes.HandleRequired, "The record has no Handle or Variant SKU, so it cannot be imported.");
        }

        state.Messages.AddRange(variant.Messages);
        if (variant.HasError)
        {
            state.Outcome = ImportRowOutcome.Error;
            return state;
        }

        // A row with a variant always has its product: both come from the same parsed record.
        if (variant.ExternalKey.Length > ImportKeyBuilder.MaxLength || product!.ExternalKey.Length > ImportKeyBuilder.MaxLength)
        {
            Fail(state, ImportMessageCodes.ExternalKeyTooLong, null, "The external key exceeds the 200-character external identifier limit.");
            return state;
        }

        MatchVariant(state, variant, catalog, decisions);
        return state;
    }

    private static RowState Terminate(RowState state, ImportRowOutcome outcome, string fallbackCode, string fallbackDescription)
    {
        state.Outcome = outcome;
        state.Messages.AddRange(state.SourceMessages);
        bool hasRequired = outcome == ImportRowOutcome.Error
            ? state.Messages.Any(message => message.Severity == ImportSeverity.Error)
            : state.Messages.Count > 0;
        if (!hasRequired)
        {
            AddMessage(state, fallbackCode, null, fallbackDescription);
        }

        return state;
    }

    private static void MatchVariant(RowState state, VariantCandidate variant, CatalogIndex catalog, ImportDecisions decisions)
    {
        if (catalog.VariantMappings.TryGetValue(variant.ExternalKey, out ExistingMappingFact? mapping))
        {
            if (catalog.VariantsById.TryGetValue(mapping.InternalId, out ExistingVariantFact? mapped))
            {
                SetMatch(state, mapped, isMapped: true);
            }
            else
            {
                Fail(state, ImportMessageCodes.ExternalRefDiverges, null, "The existing mapping for the key refers to a variant that no longer exists.");
            }

            return;
        }

        List<ExistingVariantFact> skuMatches = catalog.FindVariantsBySku(variant.Sku);
        if (skuMatches.Any(existing => catalog.MappedVariantIds.Contains(existing.VariantId)))
        {
            Fail(state, ImportMessageCodes.SkuMappedToOtherKey, SkuColumn, "The SKU belongs to an existing variant that is already mapped to a different Shopify key.");
            return;
        }

        if (skuMatches.Count == 1)
        {
            ExistingVariantFact existing = skuMatches[0];
            string productName = catalog.ProductsById.TryGetValue(existing.ProductId, out ExistingProductFact? owner) ? owner.Name : string.Empty;
            state.Suggestion = new SkuSuggestion(existing.ProductId, existing.VariantId, existing.Sku, productName);

            if (decisions.AcceptedSuggestions.Contains(state.RecordNumber))
            {
                SetMatch(state, existing, isMapped: false);
            }
            else if (decisions.DeclinedSuggestions.Contains(state.RecordNumber))
            {
                state.Outcome = ImportRowOutcome.Skipped;
                AddMessage(state, ImportMessageCodes.SkuSuggestionDeclined, SkuColumn, "The suggested match with the existing variant of the same SKU was declined.");
            }
            else
            {
                state.Outcome = ImportRowOutcome.Skipped;
                AddMessage(state, ImportMessageCodes.SkuSuggestionPending, SkuColumn, "The SKU already exists in the catalog and awaits an accept or decline decision.");
            }

            return;
        }

        state.Outcome = ImportRowOutcome.Create;
        state.IsLive = true;
    }

    private static void SetMatch(RowState state, ExistingVariantFact existing, bool isMapped)
    {
        state.Outcome = ImportRowOutcome.Unchanged;
        state.IsLive = true;
        state.IsMapped = isMapped;
        state.MatchedVariantId = existing.VariantId;
        state.MatchedProductId = existing.ProductId;
    }

    // ---- Pass 2: Handle and catalog rules, then differences (planner rules 11 to 16) ----

    private static void ValidateAndDiff(List<RowState> states, CatalogIndex catalog)
    {
        List<List<RowState>> handles = states
            .Where(state => state.Product is not null)
            .GroupBy(state => state.PlannedProduct.FirstRecordNumber)
            .Select(group => group.ToList())
            .ToList();

        foreach (List<RowState> handleRows in handles)
        {
            ApplyHandleSpansRule(handleRows, catalog);
        }

        foreach (RowState state in states.Where(state => state.IsLive))
        {
            ApplyArchivedRule(state, catalog);
        }

        ApplyBarcodeRule(states, catalog);

        foreach (List<RowState> handleRows in handles)
        {
            ApplyReferencesAndDifferences(handleRows, catalog);
        }
    }

    private static void ApplyHandleSpansRule(List<RowState> handleRows, CatalogIndex catalog)
    {
        List<RowState> live = handleRows.Where(state => state.IsLive).ToList();
        if (live.Count == 0)
        {
            return;
        }

        List<Guid> matchedProducts = live
            .Where(state => state.MatchedVariantId is not null)
            .Select(state => state.RequiredMatchedProductId)
            .Distinct()
            .ToList();
        Guid? mappedProduct = catalog.FindMappedProduct(live[0].PlannedProduct.ExternalKey);

        bool spans = matchedProducts.Count > 1
            || (mappedProduct is Guid mapped && matchedProducts.Any(id => id != mapped));
        if (spans)
        {
            foreach (RowState state in live)
            {
                Fail(state, ImportMessageCodes.HandleSpansProducts, null, "The Handle matches variants of several existing products.");
            }

            return;
        }

        if (mappedProduct is Guid existingMapped && !catalog.ProductsById.ContainsKey(existingMapped))
        {
            foreach (RowState state in live)
            {
                Fail(state, ImportMessageCodes.ExternalRefDiverges, null, "The existing mapping for the product key refers to a product that no longer exists.");
            }
        }
    }

    private static void ApplyArchivedRule(RowState state, CatalogIndex catalog)
    {
        if (state.MatchedVariantId is not Guid variantId)
        {
            return;
        }

        bool variantArchived = catalog.VariantsById[variantId].IsArchived;
        bool productArchived = catalog.ProductsById.TryGetValue(state.RequiredMatchedProductId, out ExistingProductFact? product) && product.IsArchived;
        if (variantArchived || productArchived)
        {
            state.Outcome = ImportRowOutcome.Skipped;
            state.IsLive = false;
            AddMessage(state, ImportMessageCodes.MatchedRecordArchived, null, "The matched catalog record is archived, so the row is skipped.");
        }
    }

    private static void ApplyBarcodeRule(List<RowState> states, CatalogIndex catalog)
    {
        // Only rows with a barcode are kept, so the Barcode! reads below are safe.
        List<RowState> live = states.Where(state => state.IsLive && state.PlannedVariant.Barcode is not null).ToList();
        HashSet<string> repeatedInFile = live
            .GroupBy(state => state.PlannedVariant.Barcode!, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);

        foreach (RowState state in live)
        {
            string barcode = state.PlannedVariant.Barcode!;
            bool duplicatesExisting = catalog.Variants.Any(existing =>
                string.Equals(existing.Barcode, barcode, StringComparison.Ordinal) && existing.VariantId != state.MatchedVariantId);

            if (duplicatesExisting || repeatedInFile.Contains(barcode))
            {
                Fail(state, ImportMessageCodes.BarcodeDuplicate, BarcodeColumn, "The barcode duplicates the barcode of another variant.");
            }
        }
    }

    private static void ApplyReferencesAndDifferences(List<RowState> handleRows, CatalogIndex catalog)
    {
        List<RowState> live = handleRows.Where(state => state.IsLive).ToList();
        if (live.Count == 0)
        {
            return;
        }

        ProductCandidate product = live[0].PlannedProduct;
        Guid? mappedProduct = catalog.FindMappedProduct(product.ExternalKey);
        Guid? matchedProduct = live.Where(state => state.MatchedProductId is not null).Select(state => state.MatchedProductId).FirstOrDefault();
        Guid? resolvedProduct = matchedProduct ?? mappedProduct;

        List<ExistingExternalRefFact> keyRefs = catalog.FindRefs(ProductOwnerType, product.ExternalKey);
        bool productDiverges = mappedProduct is Guid mapped
            ? keyRefs.Any(reference => reference.OwnerId != mapped)
            : keyRefs.Count > 0;
        if (productDiverges)
        {
            foreach (RowState state in live)
            {
                Fail(state, ImportMessageCodes.ExternalRefDiverges, null, "An external reference with the product key belongs to a different record than the mapping.");
            }

            return;
        }

        foreach (RowState state in live)
        {
            state.Disposition = resolvedProduct is Guid productId
                ? ProductDisposition.UseExisting(productId)
                : ProductDisposition.CreateNew;
            state.MatchedProductId = state.MatchedVariantId is null ? resolvedProduct : state.MatchedProductId;
            state.NeedsProductMapping = mappedProduct is null;

            if (!ApplyVariantReferenceRules(state, catalog))
            {
                continue;
            }

            if (state.MatchedVariantId is not null)
            {
                ApplyDifferences(state, catalog);
                if (state.RecordNumber == product.FirstRecordNumber && mappedProduct is not null)
                {
                    ApplyProductReferenceWarnings(state, mappedProduct.Value, keyRefs, catalog);
                }
            }
        }
    }

    // Returns false when the row failed the divergence rule.
    private static bool ApplyVariantReferenceRules(RowState state, CatalogIndex catalog)
    {
        VariantCandidate variant = state.PlannedVariant;
        List<ExistingExternalRefFact> keyRefs = catalog.FindRefs(VariantOwnerType, variant.ExternalKey);

        bool diverges = state.IsMapped
            ? keyRefs.Any(reference => reference.OwnerId != state.MatchedVariantId)
            : keyRefs.Count > 0;
        if (diverges)
        {
            Fail(state, ImportMessageCodes.ExternalRefDiverges, null, "An external reference with the variant key belongs to a different record than the mapping, or has no mapping.");
            return false;
        }

        if (state.MatchedVariantId is not Guid variantId)
        {
            return true;
        }

        if (!state.IsMapped)
        {
            state.NeedsExternalRef = true;
            return true;
        }

        if (keyRefs.Count > 0)
        {
            return true;
        }

        if (catalog.FindRefsByOwner(VariantOwnerType, variantId).Count > 0)
        {
            AddOnce(state, ImportMessageCodes.ExternalRefKeyDiffers, null, "The existing external reference carries a different key than the mapping. The mapping is authoritative and the reference is left unchanged.");
        }
        else
        {
            state.NeedsExternalRef = true;
            AddOnce(state, ImportMessageCodes.ExternalRefMissing, null, "The external reference is missing and is created when this row is applied.");
        }

        return true;
    }

    private static void ApplyProductReferenceWarnings(
        RowState state,
        Guid mappedProduct,
        List<ExistingExternalRefFact> keyRefs,
        CatalogIndex catalog)
    {
        if (keyRefs.Count > 0)
        {
            return;
        }

        if (catalog.FindRefsByOwner(ProductOwnerType, mappedProduct).Count > 0)
        {
            AddOnce(state, ImportMessageCodes.ExternalRefKeyDiffers, null, "The existing product external reference carries a different key than the mapping. The mapping is authoritative and the reference is left unchanged.");
        }
        else
        {
            state.NeedsExternalRef = true;
            AddOnce(state, ImportMessageCodes.ExternalRefMissing, null, "The product external reference is missing and is created when this row is applied.");
        }
    }

    private static void ApplyDifferences(RowState state, CatalogIndex catalog)
    {
        ExistingVariantFact existingVariant = catalog.VariantsById[state.RequiredMatchedVariantId];
        state.VariantDiffs = DiffVariant(state.PlannedVariant, existingVariant);

        if (state.RecordNumber == state.PlannedProduct.FirstRecordNumber
            && catalog.ProductsById.TryGetValue(state.RequiredMatchedProductId, out ExistingProductFact? existingProduct))
        {
            state.ProductDiffs = DiffProduct(state.PlannedProduct, existingProduct);
        }

        state.Outcome = state.VariantDiffs.Count > 0 || state.ProductDiffs.Count > 0
            ? ImportRowOutcome.Update
            : ImportRowOutcome.Unchanged;
    }

    private static List<FieldDiff> DiffVariant(VariantCandidate candidate, ExistingVariantFact existing)
    {
        List<FieldDiff> diffs = [];
        if (candidate.RetailPrice is decimal price && existing.RetailPrice != price)
        {
            diffs.Add(new FieldDiff(RetailPriceField, FormatPrice(existing.RetailPrice), FormatPrice(price)));
        }

        if (candidate.Barcode is string barcode && !string.Equals(existing.Barcode, barcode, StringComparison.Ordinal))
        {
            diffs.Add(new FieldDiff(BarcodeField, existing.Barcode, barcode));
        }

        return diffs;
    }

    private static List<FieldDiff> DiffProduct(ProductCandidate candidate, ExistingProductFact existing)
    {
        List<FieldDiff> diffs = [];
        AddTextDiff(diffs, NameField, existing.Name, candidate.Title);
        AddTextDiff(diffs, CategoryField, existing.Category, candidate.ShopifyType);
        AddTextDiff(diffs, PublicDescriptionField, existing.PublicDescription, candidate.Description);
        return diffs;
    }

    private static void AddTextDiff(List<FieldDiff> diffs, string field, string? before, string? after)
    {
        if (after is not null && !string.Equals(before, after, StringComparison.Ordinal))
        {
            diffs.Add(new FieldDiff(field, before, after));
        }
    }

    private static string? FormatPrice(decimal? value)
    {
        return value?.ToString(PriceFormat, CultureInfo.InvariantCulture);
    }

    // ---- Message helpers ----

    private static void AddMessage(RowState state, string code, string? column, string description)
    {
        state.Messages.Add(ImportMessage.Create(code, state.RecordNumber, state.LineNumber, column, description));
    }

    private static void AddOnce(RowState state, string code, string? column, string description)
    {
        if (!state.Messages.Any(message => message.Code == code))
        {
            AddMessage(state, code, column, description);
        }
    }

    private static void Fail(RowState state, string code, string? column, string description)
    {
        state.Outcome = ImportRowOutcome.Error;
        state.IsLive = false;
        state.NeedsExternalRef = false;
        state.Disposition = ProductDisposition.NotApplicable;
        AddMessage(state, code, column, description);
    }

    // ---- Result assembly ----

    private static ImportPlanRow ToPlanRow(RowState state)
    {
        return new ImportPlanRow(
            state.RecordNumber,
            state.LineNumber,
            state.Handle ?? state.Product?.Handle,
            state.Variant?.Sku ?? state.Sku,
            state.Outcome,
            state.Product?.ShopifyType,
            state.Variant?.VariantName,
            state.MatchedProductId,
            state.MatchedVariantId,
            state.Suggestion,
            state.Disposition,
            state.ProductDiffs,
            state.VariantDiffs,
            state.Product?.ExternalKey ?? string.Empty,
            state.Variant?.ExternalKey,
            state.NeedsExternalRef,
            state.Messages,
            state.NeedsProductMapping);
    }

    private static List<TypeTrackingRow> BuildTypeTable(List<ImportPlanRow> rows)
    {
        List<TypeTrackingRow> table = [];
        Dictionary<string, int> positions = new(StringComparer.Ordinal);

        foreach (ImportPlanRow row in rows.Where(row => row.Outcome == ImportRowOutcome.Create))
        {
            string key = TypeTrackingSuggestion.TypeKey(row.ShopifyType);
            if (positions.TryGetValue(key, out int position))
            {
                table[position] = table[position] with { VariantCount = table[position].VariantCount + 1 };
            }
            else
            {
                positions[key] = table.Count;
                table.Add(new TypeTrackingRow(
                    key,
                    string.IsNullOrWhiteSpace(row.ShopifyType) ? TypeTrackingSuggestion.NoTypeLabel : row.ShopifyType.Trim(),
                    1,
                    TypeTrackingSuggestion.Suggest(row.ShopifyType)));
            }
        }

        return table;
    }

    private static Dictionary<ImportRowOutcome, int> CountOutcomes(List<ImportPlanRow> rows)
    {
        Dictionary<ImportRowOutcome, int> counts = Enum.GetValues<ImportRowOutcome>().ToDictionary(outcome => outcome, _ => 0);
        foreach (ImportPlanRow row in rows)
        {
            counts[row.Outcome]++;
        }

        return counts;
    }

    private static Dictionary<ImportSeverity, int> CountSeverities(List<ImportPlanRow> rows)
    {
        Dictionary<ImportSeverity, int> counts = Enum.GetValues<ImportSeverity>().ToDictionary(severity => severity, _ => 0);
        foreach (ImportMessage message in rows.SelectMany(row => row.Messages))
        {
            counts[message.Severity]++;
        }

        return counts;
    }

    private sealed class RowState
    {
        public RowState(RecordDisposition disposition)
        {
            RecordNumber = disposition.RecordNumber;
            LineNumber = disposition.LineNumber;
            Handle = disposition.Handle;
            Sku = disposition.Sku;
            SourceMessages = disposition.Messages;
        }

        public int RecordNumber { get; }

        public int LineNumber { get; }

        public string? Handle { get; }

        public string? Sku { get; }

        public IReadOnlyList<ImportMessage> SourceMessages { get; }

        public ProductCandidate? Product { get; set; }

        public VariantCandidate? Variant { get; set; }

        public ImportRowOutcome Outcome { get; set; }

        public bool IsLive { get; set; }

        public bool IsMapped { get; set; }

        public bool IsArchivedSkip { get; set; }

        public Guid? MatchedProductId { get; set; }

        public Guid? MatchedVariantId { get; set; }

        // A row that is live, an archived skip, or matched has passed record parsing, so it carries a product and a variant
        // candidate, and a matched variant always comes with its matched product. These accessors state that expectation
        // and fail with a clear message (not a null dereference) if the planning order ever breaks it.
        public ProductCandidate PlannedProduct => Product ?? throw new InvalidOperationException("The row has no product candidate.");

        public VariantCandidate PlannedVariant => Variant ?? throw new InvalidOperationException("The row has no variant candidate.");

        public Guid RequiredMatchedProductId => MatchedProductId ?? throw new InvalidOperationException("The row has no matched product.");

        public Guid RequiredMatchedVariantId => MatchedVariantId ?? throw new InvalidOperationException("The row has no matched variant.");

        public SkuSuggestion? Suggestion { get; set; }

        public ProductDisposition Disposition { get; set; } = ProductDisposition.NotApplicable;

        public List<FieldDiff> ProductDiffs { get; set; } = [];

        public List<FieldDiff> VariantDiffs { get; set; } = [];

        public bool NeedsExternalRef { get; set; }

        public bool NeedsProductMapping { get; set; }

        public List<ImportMessage> Messages { get; } = [];
    }

    private sealed class CatalogIndex
    {
        private readonly Dictionary<string, List<ExistingVariantFact>> _variantsBySku;
        private readonly ILookup<(string OwnerType, string ExternalId), ExistingExternalRefFact> _refsByKey;
        private readonly ILookup<(string OwnerType, Guid OwnerId), ExistingExternalRefFact> _refsByOwner;

        public CatalogIndex(ImportCatalogFacts facts)
        {
            Variants = facts.Variants;
            ProductsById = ToDictionary(facts.Products, product => product.ProductId);
            VariantsById = ToDictionary(facts.Variants, variant => variant.VariantId);
            VariantMappings = ToMappings(facts.Mappings, VariantOwnerType);
            ProductMappings = ToMappings(facts.Mappings, ProductOwnerType);
            MappedVariantIds = VariantMappings.Values.Select(mapping => mapping.InternalId).ToHashSet();

            _variantsBySku = new Dictionary<string, List<ExistingVariantFact>>(StringComparer.OrdinalIgnoreCase);
            foreach (ExistingVariantFact variant in facts.Variants)
            {
                string sku = variant.Sku.Trim();
                if (!_variantsBySku.TryGetValue(sku, out List<ExistingVariantFact>? list))
                {
                    list = [];
                    _variantsBySku[sku] = list;
                }

                list.Add(variant);
            }

            _refsByKey = facts.ExternalRefs.ToLookup(reference => (reference.OwnerType, reference.ExternalId));
            _refsByOwner = facts.ExternalRefs.ToLookup(reference => (reference.OwnerType, reference.OwnerId));
        }

        public IReadOnlyList<ExistingVariantFact> Variants { get; }

        public Dictionary<Guid, ExistingProductFact> ProductsById { get; }

        public Dictionary<Guid, ExistingVariantFact> VariantsById { get; }

        public Dictionary<string, ExistingMappingFact> VariantMappings { get; }

        public Dictionary<string, ExistingMappingFact> ProductMappings { get; }

        public HashSet<Guid> MappedVariantIds { get; }

        public List<ExistingVariantFact> FindVariantsBySku(string sku)
        {
            return _variantsBySku.TryGetValue(sku.Trim(), out List<ExistingVariantFact>? list) ? list : [];
        }

        public Guid? FindMappedProduct(string productKey)
        {
            return ProductMappings.TryGetValue(productKey, out ExistingMappingFact? mapping) ? mapping.InternalId : null;
        }

        public List<ExistingExternalRefFact> FindRefs(string ownerType, string externalId)
        {
            return _refsByKey[(ownerType, externalId)].ToList();
        }

        public List<ExistingExternalRefFact> FindRefsByOwner(string ownerType, Guid ownerId)
        {
            return _refsByOwner[(ownerType, ownerId)].ToList();
        }

        private static Dictionary<Guid, T> ToDictionary<T>(IEnumerable<T> items, Func<T, Guid> keySelector)
        {
            Dictionary<Guid, T> result = [];
            foreach (T item in items)
            {
                result.TryAdd(keySelector(item), item);
            }

            return result;
        }

        private static Dictionary<string, ExistingMappingFact> ToMappings(IEnumerable<ExistingMappingFact> mappings, string ownerType)
        {
            Dictionary<string, ExistingMappingFact> result = new(StringComparer.Ordinal);
            foreach (ExistingMappingFact mapping in mappings.Where(mapping => string.Equals(mapping.OwnerType, ownerType, StringComparison.Ordinal)))
            {
                result.TryAdd(mapping.ExternalId, mapping);
            }

            return result;
        }
    }
}
