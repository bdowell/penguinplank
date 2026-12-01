using System.Globalization;
using CsCheck;
using PenguinPlank.Domain.Catalog.Import;
using UnitTests.CatalogImport.Support;

namespace UnitTests.CatalogImport.Generators;

/// <summary>
/// CsCheck generators for catalogs with mappings and external references. Every key is built with
/// <see cref="ImportKeyBuilder"/> from the product definitions, so the facts line up with the candidates the file
/// produces. The facts feed <see cref="InMemoryImportCatalog.FromFacts"/>.
/// </summary>
public static class CatalogGenerators
{
    private const int ExistsFlag = 1;
    private const int MappedFlag = 2;
    private const int ReferencedFlag = 4;
    private const int ArchivedFlag = 8;
    private const int PriceDiffersFlag = 16;
    private const int MaximumCode = 31;

    // Four products with one product slot and up to four variant slots each.
    private const int SlotCount = 20;

    private const short ProductIdKind = 1;
    private const short VariantIdKind = 2;

    /// <summary>Gets a generator of product definitions with a matching catalog state.</summary>
    /// <returns>The generator.</returns>
    public static Gen<CatalogScenario> Scenario()
    {
        return Gen.Select(ShopifyFileGenerators.Products(), Gen.Int[0, MaximumCode].List[SlotCount, SlotCount])
            .Select(parts => Build(parts.Item1, parts.Item2));
    }

    /// <summary>Builds the facts for product definitions from per-record state codes.</summary>
    /// <param name="products">The product definitions.</param>
    /// <param name="codes">One code per product followed by its variants; bit flags select the state.</param>
    /// <returns>The scenario.</returns>
    public static CatalogScenario Build(IReadOnlyList<ProductDefinition> products, IReadOnlyList<int> codes)
    {
        ArgumentNullException.ThrowIfNull(products);
        ArgumentNullException.ThrowIfNull(codes);

        var productFacts = new List<ExistingProductFact>();
        var variantFacts = new List<ExistingVariantFact>();
        var mappings = new List<ExistingMappingFact>();
        var references = new List<ExistingExternalRefFact>();
        int slot = 0;
        for (int index = 0; index < products.Count; index++)
        {
            ProductDefinition product = products[index];
            int productCode = codes[slot++];
            int[] variantCodes = product.Variants.Select(_ => codes[slot++]).ToArray();
            bool exists = Has(productCode, ExistsFlag) || variantCodes.Any(code => Has(code, ExistsFlag));
            if (!exists)
            {
                continue;
            }

            Guid productId = Id(ProductIdKind, index + 1);
            bool productArchived = Has(productCode, ArchivedFlag);
            string productKey = ImportKeyBuilder.ProductKey(product.Handle);
            productFacts.Add(new ExistingProductFact(productId, product.Title, product.Type, null, productArchived));
            AddLinks(InMemoryImportCatalog.ProductOwnerType, productKey, productId, productCode, mappings, references);

            for (int variantIndex = 0; variantIndex < product.Variants.Count; variantIndex++)
            {
                int code = variantCodes[variantIndex];
                if (!Has(code, ExistsFlag))
                {
                    continue;
                }

                VariantDefinition variant = product.Variants[variantIndex];
                Guid variantId = Id(VariantIdKind, ((index + 1) * 100) + variantIndex);
                decimal price = decimal.Parse(variant.Price, CultureInfo.InvariantCulture) + (Has(code, PriceDiffersFlag) ? 1m : 0m);
                variantFacts.Add(new ExistingVariantFact(
                    variantId,
                    productId,
                    variant.Sku,
                    null,
                    price,
                    productArchived || Has(code, ArchivedFlag)));
                AddLinks(
                    InMemoryImportCatalog.VariantOwnerType,
                    ImportKeyBuilder.VariantKey(product.Handle, [variant.OptionValue]),
                    variantId,
                    code,
                    mappings,
                    references);
            }
        }

        return new CatalogScenario(products, new ImportCatalogFacts(productFacts, variantFacts, mappings, references));
    }

    private static void AddLinks(
        string ownerType,
        string key,
        Guid ownerId,
        int code,
        List<ExistingMappingFact> mappings,
        List<ExistingExternalRefFact> references)
    {
        if (Has(code, MappedFlag))
        {
            mappings.Add(new ExistingMappingFact(key, ownerType, ownerId));
        }

        if (Has(code, ReferencedFlag))
        {
            references.Add(new ExistingExternalRefFact(key, ownerType, ownerId));
        }
    }

    private static bool Has(int code, int flag)
    {
        return (code & flag) != 0;
    }

    // A nonzero kind keeps these ids apart from the counter ids that InMemoryImportCatalog gives created records.
    private static Guid Id(short kind, int number)
    {
        return new Guid(number, kind, 0, new byte[8]);
    }
}
