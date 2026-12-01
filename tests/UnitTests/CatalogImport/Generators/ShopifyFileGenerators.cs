using System.Globalization;
using CsCheck;
using PenguinPlank.Domain.Catalog.Import;

namespace UnitTests.CatalogImport.Generators;

/// <summary>
/// CsCheck generators for Shopify product definitions and their rendering as multi-row records. The rendering can add
/// non-retained columns, including "Cost per item", whose every cell holds a unique sentinel.
/// </summary>
public static class ShopifyFileGenerators
{
    /// <summary>The prefix of every sentinel except the cost sentinel.</summary>
    public const string SentinelPrefix = "SENTINEL-";

    /// <summary>The prefix of the sentinels written to the "Cost per item" column.</summary>
    public const string CostSentinelPrefix = "COST-SENTINEL-";

    private const int MaximumProducts = 4;
    private const int MaximumVariants = 4;
    private const int MaximumPriceCents = 99_999;
    private const int CentsPerUnit = 100;

    private static readonly string[] s_words = ["maple", "walnut", "board", "oak", "cherry", "tray", "mug", "spoon"];
    private static readonly string[] s_types = ["Bread Board", "Cup", "Spoon", "Tray"];
    private static readonly string[] s_optionNames = ["Wood", "Size", "Finish"];

    private static readonly string[] s_retainedHeader =
    [
        "Handle", "Title", "Body (HTML)", "Type", "Status", "Option1 Name", "Option1 Value", "Variant SKU", "Variant Price",
    ];

    private static readonly string[] s_discardedHeader =
    [
        "Vendor", "Tags", "Variant Grams", "Cost per item", "SEO Title", "Care (product.metafields.custom.care)",
    ];

    /// <summary>Gets a generator of one to four products with one to four variants each.</summary>
    /// <returns>The generator. Handles, SKUs, and option values are unique by construction.</returns>
    public static Gen<ProductDefinition[]> Products()
    {
        Gen<(string, string, string, string, List<int>)> draft = Gen.Select(
            Gen.OneOfConst(s_words),
            Gen.OneOfConst(s_words),
            Gen.OneOfConst(s_types),
            Gen.OneOfConst(s_optionNames),
            Gen.Int[0, MaximumPriceCents].List[1, MaximumVariants]);
        return draft.List[1, MaximumProducts].Select(drafts => drafts.Select(Build).ToArray());
    }

    /// <summary>Gets a generator of files with sentinel cells in every non-retained column.</summary>
    /// <returns>The generator.</returns>
    public static Gen<ShopifyFileCase> File()
    {
        return Products().Select(products => Render(products, includeSentinels: true));
    }

    /// <summary>Renders product definitions as Shopify records, first record of each Handle first.</summary>
    /// <param name="products">The product definitions.</param>
    /// <param name="includeSentinels">Whether to add the non-retained columns filled with sentinels.</param>
    /// <returns>The file.</returns>
    public static ShopifyFileCase Render(IReadOnlyList<ProductDefinition> products, bool includeSentinels)
    {
        ArgumentNullException.ThrowIfNull(products);

        var header = new List<string>(s_retainedHeader);
        if (includeSentinels)
        {
            header.AddRange(s_discardedHeader);
        }

        var records = new List<IReadOnlyList<string>>();
        var sentinels = new List<string>();
        int row = 0;
        foreach (ProductDefinition product in products)
        {
            for (int variant = 0; variant < product.Variants.Count; variant++)
            {
                row++;
                var cells = new List<string>(RetainedCells(product, variant));
                if (includeSentinels)
                {
                    for (int column = 0; column < s_discardedHeader.Length; column++)
                    {
                        string sentinel = s_discardedHeader[column] == "Cost per item"
                            ? $"{CostSentinelPrefix}{row}.19"
                            : $"{SentinelPrefix}{row}-{column}";
                        cells.Add(sentinel);
                        sentinels.Add(sentinel);
                    }
                }

                records.Add(cells);
            }
        }

        string text = CsvWriter.Format(new CsvTable(header, records), neutralizeFormulas: false);
        return new ShopifyFileCase(products, text, sentinels);
    }

    private static ProductDefinition Build((string First, string Second, string Type, string OptionName, List<int> PriceCents) draft, int index)
    {
        VariantDefinition[] variants = draft.PriceCents
            .Select((cents, variant) => new VariantDefinition(
                $"SKU-{index}-{variant}",
                $"{draft.First} {variant}",
                (cents / (decimal)CentsPerUnit).ToString("0.00", CultureInfo.InvariantCulture)))
            .ToArray();
        return new ProductDefinition(
            $"{draft.First}-{draft.Second}-{index}",
            $"{draft.First} {draft.Second} {index}",
            draft.Type,
            draft.OptionName,
            variants);
    }

    private static string[] RetainedCells(ProductDefinition product, int variantIndex)
    {
        VariantDefinition variant = product.Variants[variantIndex];
        return variantIndex == 0
            ? [product.Handle, product.Title, $"<p>{product.Title}</p>", product.Type, "active", product.OptionName, variant.OptionValue, variant.Sku, variant.Price]
            : [product.Handle, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, variant.OptionValue, variant.Sku, variant.Price];
    }
}
