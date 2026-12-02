using System.Text;
using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Application.ShopifySync;

/// <summary>
/// Turns a Shopify snapshot into the CSV the existing catalog import flow reads, so the API sync goes through the
/// same decoding, planning, preview, and apply steps as an uploaded product export.
/// </summary>
public static class ShopifyCatalogCsvBuilder
{
    private const int OptionCount = 3;

    private static readonly string[] s_header =
    [
        "Handle",
        "Title",
        "Body (HTML)",
        "Type",
        "Status",
        "Option1 Name",
        "Option1 Value",
        "Option2 Name",
        "Option2 Value",
        "Option3 Name",
        "Option3 Value",
        "Variant SKU",
        "Variant Price",
        "Variant Barcodes",
    ];

    /// <summary>Builds the CSV bytes: product values on a product's first record, variant values on every record.</summary>
    /// <param name="products">The Shopify products.</param>
    /// <returns>UTF-8 CSV bytes without a byte order mark.</returns>
    public static byte[] Build(IReadOnlyList<ShopifyProduct> products)
    {
        ArgumentNullException.ThrowIfNull(products);

        var records = new List<IReadOnlyList<string>>();
        foreach (ShopifyProduct product in products)
        {
            // A product without variants has no record to carry it, so the import cannot see it.
            for (int index = 0; index < product.Variants.Count; index++)
            {
                records.Add(BuildRecord(product, product.Variants[index], isFirst: index == 0));
            }
        }

        string csv = CsvWriter.Format(new CsvTable(s_header, records), neutralizeFormulas: false);
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(csv);
    }

    /// <summary>Gets the variant External_Key the import flow derives for a Shopify variant.</summary>
    /// <param name="product">The product.</param>
    /// <param name="variant">The variant.</param>
    /// <returns>The variant key.</returns>
    public static string VariantKey(ShopifyProduct product, ShopifyVariant variant)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(variant);
        return ImportKeyBuilder.VariantKey(product.Handle, PadOptions(variant.OptionValues));
    }

    private static List<string> BuildRecord(ShopifyProduct product, ShopifyVariant variant, bool isFirst)
    {
        string[] names = PadOptions(product.OptionNames);
        string[] values = PadOptions(variant.OptionValues);

        var record = new List<string>(s_header.Length)
        {
            product.Handle,
            isFirst ? product.Title : string.Empty,
            isFirst ? product.DescriptionHtml ?? string.Empty : string.Empty,
            isFirst ? product.ProductType ?? string.Empty : string.Empty,
            isFirst ? product.Status?.ToLowerInvariant() ?? string.Empty : string.Empty,
        };

        for (int position = 0; position < OptionCount; position++)
        {
            record.Add(isFirst ? names[position] : string.Empty);
            record.Add(values[position]);
        }

        record.Add(variant.Sku ?? string.Empty);
        record.Add(variant.Price ?? string.Empty);
        record.Add(variant.Barcode ?? string.Empty);
        return record;
    }

    private static string[] PadOptions(IReadOnlyList<string> options)
    {
        var padded = new string[OptionCount];
        for (int position = 0; position < OptionCount; position++)
        {
            padded[position] = position < options.Count ? options[position] ?? string.Empty : string.Empty;
        }

        return padded;
    }
}
