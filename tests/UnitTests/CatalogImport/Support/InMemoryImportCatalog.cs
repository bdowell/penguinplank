using System.Globalization;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;

namespace UnitTests.CatalogImport.Support;

/// <summary>
/// Test support: a pure in-memory model of the catalog that applies the selected rows of an
/// <see cref="ImportPlan"/> with the documented apply rules (catalog-csv-import design, "Apply"). It is the oracle
/// for properties 18, 19, and 21 and is itself covered by example tests.
/// </summary>
/// <remarks>
/// Rules modelled: a Create row creates its Product once per Handle (Draft, empty internal notes) and one variant
/// with the confirmed tracking mode; every created record gets one mapping and one external reference with the same
/// key; an Update row changes only the Channel_Owned_Fields listed in its differences; a missing mapping or
/// reference is added and an existing one is never changed or deleted; nothing is archived, unarchived, or deleted.
/// The model holds no pieces, stock, care, wood, media, listing, or cost records, so none can be created.
/// An apply is atomic: it fails with <see cref="ImportApplyException"/> and leaves the model unchanged.
/// </remarks>
public sealed class InMemoryImportCatalog
{
    /// <summary>The owner type of product mappings and references.</summary>
    public const string ProductOwnerType = "Product";

    /// <summary>The owner type of variant mappings and references.</summary>
    public const string VariantOwnerType = "ProductVariant";

    private const string RetailPriceField = "RetailPrice";
    private const string BarcodeField = "Barcode";
    private const string NameField = "Name";
    private const string CategoryField = "Category";
    private const string PublicDescriptionField = "PublicDescription";

    private readonly string _platform;
    private readonly Func<Guid> _newId;
    private IReadOnlyList<ModelProduct> _products;
    private IReadOnlyList<ModelVariant> _variants;
    private IReadOnlyList<ModelMapping> _mappings;
    private IReadOnlyList<ModelExternalRef> _externalRefs;

    /// <summary>Creates a model from explicit records.</summary>
    /// <param name="platform">The platform of the connection; every created reference carries it.</param>
    /// <param name="products">The existing products.</param>
    /// <param name="variants">The existing variants.</param>
    /// <param name="mappings">The existing mappings of the connection.</param>
    /// <param name="externalRefs">The existing external references on the connection platform.</param>
    /// <param name="newId">The generator of identifiers for created records; defaults to a deterministic counter.</param>
    public InMemoryImportCatalog(
        string platform,
        IEnumerable<ModelProduct> products,
        IEnumerable<ModelVariant> variants,
        IEnumerable<ModelMapping> mappings,
        IEnumerable<ModelExternalRef> externalRefs,
        Func<Guid>? newId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);
        ArgumentNullException.ThrowIfNull(products);
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(mappings);
        ArgumentNullException.ThrowIfNull(externalRefs);

        _platform = platform;
        _newId = newId ?? CreateCounterIdGenerator();
        _products = products.ToList();
        _variants = variants.ToList();
        _mappings = mappings.ToList();
        _externalRefs = externalRefs.ToList();
    }

    /// <summary>The products, in creation order.</summary>
    public IReadOnlyList<ModelProduct> Products => _products;

    /// <summary>The variants, in creation order.</summary>
    public IReadOnlyList<ModelVariant> Variants => _variants;

    /// <summary>The mappings, in creation order.</summary>
    public IReadOnlyList<ModelMapping> Mappings => _mappings;

    /// <summary>The external references, in creation order.</summary>
    public IReadOnlyList<ModelExternalRef> ExternalRefs => _externalRefs;

    /// <summary>
    /// Builds a model from planner facts. Fields the facts do not carry get distinctive non-default values
    /// (internal notes, Published state, Serialized mode, wholesale price) so that a test detects any change to them.
    /// </summary>
    /// <param name="platform">The platform of the connection.</param>
    /// <param name="facts">The facts.</param>
    /// <param name="newId">The generator of identifiers for created records.</param>
    /// <returns>The model.</returns>
    public static InMemoryImportCatalog FromFacts(string platform, ImportCatalogFacts facts, Func<Guid>? newId = null)
    {
        ArgumentNullException.ThrowIfNull(facts);

        return new InMemoryImportCatalog(
            platform,
            facts.Products.Select(product => new ModelProduct(
                product.ProductId,
                product.Name,
                product.Category,
                product.PublicDescription,
                "existing internal notes",
                PublicationState.PublicApproved,
                product.IsArchived)),
            facts.Variants.Select(variant => new ModelVariant(
                variant.VariantId,
                variant.ProductId,
                variant.Sku,
                variant.Barcode,
                variant.RetailPrice,
                "existing name",
                TrackingMode.Serialized,
                "existing unit",
                9.99m,
                variant.IsArchived)),
            facts.Mappings.Select(mapping => new ModelMapping(mapping.OwnerType, mapping.ExternalId, mapping.InternalId)),
            facts.ExternalRefs.Select(reference => new ModelExternalRef(platform, reference.OwnerType, reference.ExternalId, reference.OwnerId)),
            newId);
    }

    /// <summary>Returns the planner facts that describe the current state of the model.</summary>
    /// <returns>The facts.</returns>
    public ImportCatalogFacts ToFacts()
    {
        return new ImportCatalogFacts(
            _products.Select(product => new ExistingProductFact(
                product.ProductId,
                product.Name,
                product.Category,
                product.PublicDescription,
                product.IsArchived)).ToList(),
            _variants.Select(variant => new ExistingVariantFact(
                variant.VariantId,
                variant.ProductId,
                variant.Sku,
                variant.Barcode,
                variant.RetailPrice,
                variant.IsArchived)).ToList(),
            _mappings.Select(mapping => new ExistingMappingFact(mapping.ExternalKey, mapping.OwnerType, mapping.InternalId)).ToList(),
            _externalRefs.Select(reference => new ExistingExternalRefFact(reference.ExternalId, reference.OwnerType, reference.OwnerId)).ToList());
    }

    /// <summary>Applies the selected Create and Update rows of a plan, atomically.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="candidates">The candidates the plan was computed from; Create rows take their values from them.</param>
    /// <param name="decisions">The decisions; the confirmed tracking mode of each Type comes from them.</param>
    /// <param name="selectedRecordNumbers">The selected record numbers. Rows with another outcome are ignored.</param>
    /// <param name="unitOfMeasure">The unit of measure given to created variants.</param>
    /// <returns>The counts of what changed.</returns>
    /// <exception cref="ImportApplyException">A rule was violated; the model is unchanged.</exception>
    public ImportApplyCounts Apply(
        ImportPlan plan,
        ImportCandidates candidates,
        ImportDecisions decisions,
        IReadOnlySet<int> selectedRecordNumbers,
        string unitOfMeasure)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentNullException.ThrowIfNull(selectedRecordNumbers);
        ArgumentException.ThrowIfNullOrWhiteSpace(unitOfMeasure);

        ApplySession session = new(this, candidates, decisions, unitOfMeasure);
        foreach (ImportPlanRow row in plan.Rows.Where(row => selectedRecordNumbers.Contains(row.RecordNumber)))
        {
            switch (row.Outcome)
            {
                case ImportRowOutcome.Create:
                    session.ApplyCreate(row);
                    break;
                case ImportRowOutcome.Update:
                    session.ApplyUpdate(row);
                    break;
            }
        }

        _products = session.Products;
        _variants = session.Variants;
        _mappings = session.Mappings;
        _externalRefs = session.ExternalRefs;
        return session.ToCounts();
    }

    private static Func<Guid> CreateCounterIdGenerator()
    {
        int counter = 0;
        return () => new Guid(Interlocked.Increment(ref counter), 0, 0, new byte[8]);
    }

    /// <summary>The working copy of one apply; it is committed only when every selected row succeeded.</summary>
    private sealed class ApplySession
    {
        private readonly InMemoryImportCatalog _owner;
        private readonly ImportCandidates _candidates;
        private readonly ImportDecisions _decisions;
        private readonly string _unitOfMeasure;
        private readonly List<ModelProduct> _products;
        private readonly List<ModelVariant> _variants;
        private readonly List<ModelMapping> _mappings;
        private readonly List<ModelExternalRef> _externalRefs;
        private readonly Dictionary<string, Guid> _productsCreatedByKey = new(StringComparer.Ordinal);
        private readonly HashSet<Guid> _productsUpdated = [];
        private readonly HashSet<Guid> _variantsUpdated = [];
        private int _productsCreated;
        private int _variantsCreated;
        private int _mappingsCreated;
        private int _externalRefsCreated;

        public ApplySession(InMemoryImportCatalog owner, ImportCandidates candidates, ImportDecisions decisions, string unitOfMeasure)
        {
            _owner = owner;
            _candidates = candidates;
            _decisions = decisions;
            _unitOfMeasure = unitOfMeasure;
            _products = [.. owner._products];
            _variants = [.. owner._variants];
            _mappings = [.. owner._mappings];
            _externalRefs = [.. owner._externalRefs];
        }

        public IReadOnlyList<ModelProduct> Products => _products;

        public IReadOnlyList<ModelVariant> Variants => _variants;

        public IReadOnlyList<ModelMapping> Mappings => _mappings;

        public IReadOnlyList<ModelExternalRef> ExternalRefs => _externalRefs;

        public ImportApplyCounts ToCounts()
        {
            return new ImportApplyCounts(
                _productsCreated,
                _variantsCreated,
                _productsUpdated.Count,
                _variantsUpdated.Count,
                _mappingsCreated,
                _externalRefsCreated);
        }

        public void ApplyCreate(ImportPlanRow row)
        {
            ProductCandidate product = _candidates.Products.FirstOrDefault(candidate => candidate.ExternalKey == row.ProductKey)
                ?? throw new ImportApplyException($"Record {row.RecordNumber}: no product candidate for the key.");
            VariantCandidate variant = product.Variants.FirstOrDefault(candidate => candidate.RecordNumber == row.RecordNumber)
                ?? throw new ImportApplyException($"Record {row.RecordNumber}: no variant candidate.");
            string variantKey = row.VariantKey
                ?? throw new ImportApplyException($"Record {row.RecordNumber}: a Create row has no variant key.");
            if (!_decisions.TypeTracking.TryGetValue(TypeTrackingSuggestion.TypeKey(row.ShopifyType), out TrackingMode trackingMode))
            {
                throw new ImportApplyException($"Record {row.RecordNumber}: the Type has no confirmed tracking mode.");
            }

            Guid productId = ResolveProductForCreate(row, product);
            EnsureSkuAndBarcodeAvailable(variant.Sku, variant.Barcode, exceptVariantId: null);

            Guid variantId = _owner._newId();
            _variants.Add(new ModelVariant(
                variantId,
                productId,
                variant.Sku,
                variant.Barcode,
                variant.RetailPrice,
                row.VariantName,
                trackingMode,
                _unitOfMeasure,
                null,
                false));
            _variantsCreated++;
            AddMapping(VariantOwnerType, variantKey, variantId);
            AddExternalRef(VariantOwnerType, variantKey, variantId);
        }

        public void ApplyUpdate(ImportPlanRow row)
        {
            Guid variantId = row.MatchedVariantId ?? throw new ImportApplyException($"Record {row.RecordNumber}: an Update row has no matched variant.");
            Guid productId = row.MatchedProductId ?? throw new ImportApplyException($"Record {row.RecordNumber}: an Update row has no matched product.");
            ModelVariant variant = _variants.FirstOrDefault(existing => existing.VariantId == variantId)
                ?? throw new ImportApplyException($"Record {row.RecordNumber}: the matched variant does not exist.");
            ModelProduct product = _products.FirstOrDefault(existing => existing.ProductId == productId)
                ?? throw new ImportApplyException($"Record {row.RecordNumber}: the matched product does not exist.");
            if (variant.IsArchived || product.IsArchived)
            {
                throw new ImportApplyException($"Record {row.RecordNumber}: the matched record is archived.");
            }

            foreach (FieldDiff diff in row.VariantDiffs)
            {
                variant = ApplyVariantDiff(row, variant, diff);
            }

            foreach (FieldDiff diff in row.ProductDiffs)
            {
                product = ApplyProductDiff(row, product, diff);
            }

            if (row.VariantDiffs.Count > 0)
            {
                Replace(_variants, variantId, variant, existing => existing.VariantId);
                _variantsUpdated.Add(variantId);
            }

            if (row.ProductDiffs.Count > 0)
            {
                Replace(_products, productId, product, existing => existing.ProductId);
                _productsUpdated.Add(productId);
            }

            if (row.NeedsExternalRef)
            {
                if (row.VariantKey is not null)
                {
                    EnsureLinked(VariantOwnerType, row.VariantKey, variantId);
                }

                EnsureLinked(ProductOwnerType, row.ProductKey, productId);
            }
        }

        private static void Replace<T>(List<T> list, Guid id, T replacement, Func<T, Guid> idOf)
        {
            int index = list.FindIndex(item => idOf(item) == id);
            list[index] = replacement;
        }

        private Guid ResolveProductForCreate(ImportPlanRow row, ProductCandidate product)
        {
            switch (row.ProductDisposition.Kind)
            {
                case ProductDispositionKind.UseExisting:
                    Guid existingId = row.ProductDisposition.ProductId
                        ?? throw new ImportApplyException($"Record {row.RecordNumber}: the existing product is not identified.");
                    ModelProduct existing = _products.FirstOrDefault(candidate => candidate.ProductId == existingId)
                        ?? throw new ImportApplyException($"Record {row.RecordNumber}: the existing product does not exist.");
                    return existing.IsArchived
                        ? throw new ImportApplyException($"Record {row.RecordNumber}: the existing product is archived.")
                        : existingId;
                case ProductDispositionKind.CreateNew:
                    if (_productsCreatedByKey.TryGetValue(row.ProductKey, out Guid createdId))
                    {
                        return createdId;
                    }

                    Guid productId = _owner._newId();
                    _products.Add(new ModelProduct(
                        productId,
                        product.Title ?? product.Handle,
                        product.ShopifyType,
                        product.Description,
                        null,
                        PublicationState.Draft,
                        false));
                    _productsCreated++;
                    _productsCreatedByKey[row.ProductKey] = productId;
                    AddMapping(ProductOwnerType, row.ProductKey, productId);
                    AddExternalRef(ProductOwnerType, row.ProductKey, productId);
                    return productId;
                default:
                    throw new ImportApplyException($"Record {row.RecordNumber}: a Create row has no product disposition.");
            }
        }

        private ModelVariant ApplyVariantDiff(ImportPlanRow row, ModelVariant variant, FieldDiff diff)
        {
            switch (diff.Field)
            {
                case RetailPriceField:
                    return variant with { RetailPrice = ParsePrice(row, diff.After) };
                case BarcodeField:
                    EnsureSkuAndBarcodeAvailable(sku: null, diff.After, variant.VariantId);
                    return variant with { Barcode = diff.After };
                default:
                    throw new ImportApplyException($"Record {row.RecordNumber}: {diff.Field} is not a Channel_Owned_Field of a variant.");
            }
        }

        private static ModelProduct ApplyProductDiff(ImportPlanRow row, ModelProduct product, FieldDiff diff)
        {
            switch (diff.Field)
            {
                case NameField:
                    return product with { Name = diff.After ?? product.Name };
                case CategoryField:
                    return product with { Category = diff.After };
                case PublicDescriptionField:
                    return product with { PublicDescription = diff.After };
                default:
                    throw new ImportApplyException($"Record {row.RecordNumber}: {diff.Field} is not a Channel_Owned_Field of a product.");
            }
        }

        private static decimal ParsePrice(ImportPlanRow row, string? text)
        {
            return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal price)
                ? price
                : throw new ImportApplyException($"Record {row.RecordNumber}: the price is not a number.");
        }

        private void EnsureSkuAndBarcodeAvailable(string? sku, string? barcode, Guid? exceptVariantId)
        {
            foreach (ModelVariant existing in _variants.Where(existing => existing.VariantId != exceptVariantId))
            {
                if (sku is not null && string.Equals(existing.Sku.Trim(), sku.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    throw new ImportApplyException("The SKU is already used by another variant.");
                }

                if (barcode is not null && string.Equals(existing.Barcode, barcode, StringComparison.Ordinal))
                {
                    throw new ImportApplyException("The barcode is already used by another variant.");
                }
            }
        }

        // Adds the mapping and the reference only when they are absent. Existing ones are never changed.
        private void EnsureLinked(string ownerType, string key, Guid ownerId)
        {
            ModelMapping? mapping = _mappings.FirstOrDefault(existing => existing.ExternalKey == key);
            if (mapping is null)
            {
                AddMapping(ownerType, key, ownerId);
            }
            else if (mapping.OwnerType != ownerType || mapping.InternalId != ownerId)
            {
                throw new ImportApplyException($"The key {key} is mapped to a different record.");
            }

            bool keyHasReference = _externalRefs.Any(reference => reference.OwnerType == ownerType && reference.ExternalId == key);
            bool ownerHasReference = _externalRefs.Any(reference => reference.OwnerType == ownerType && reference.OwnerId == ownerId);
            if (!keyHasReference && !ownerHasReference)
            {
                AddExternalRef(ownerType, key, ownerId);
            }
        }

        private void AddMapping(string ownerType, string key, Guid ownerId)
        {
            if (_mappings.Any(existing => existing.ExternalKey == key))
            {
                throw new ImportApplyException($"The key {key} is already mapped.");
            }

            _mappings.Add(new ModelMapping(ownerType, key, ownerId));
            _mappingsCreated++;
        }

        private void AddExternalRef(string ownerType, string key, Guid ownerId)
        {
            if (_externalRefs.Any(existing => existing.OwnerType == ownerType && existing.ExternalId == key))
            {
                throw new ImportApplyException($"An external reference with the key {key} already exists.");
            }

            _externalRefs.Add(new ModelExternalRef(_owner._platform, ownerType, key, ownerId));
            _externalRefsCreated++;
        }
    }
}
