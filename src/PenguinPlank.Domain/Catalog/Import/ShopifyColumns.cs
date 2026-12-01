using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Classifies Shopify export headers. Only the retained columns are ever read; every other column,
/// including "Cost per item", is discarded by the parser as each record is read.
/// </summary>
public static partial class ShopifyColumns
{
    /// <summary>The header of the product handle column.</summary>
    public const string Handle = "Handle";

    /// <summary>The header of the product title column.</summary>
    public const string Title = "Title";

    /// <summary>The header of the variant SKU column.</summary>
    public const string VariantSku = "Variant SKU";

    private static readonly FrozenSet<string> s_retainedHeaders = new[]
    {
        Handle,
        Title,
        "Body (HTML)",
        "Type",
        "Status",
        "Option1 Name",
        "Option1 Value",
        "Option2 Name",
        "Option2 Value",
        "Option3 Name",
        "Option3 Value",
        VariantSku,
        "Variant Price",
        "Variant Barcodes",
        "Image Src",
        "Published",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] s_requiredHeaders = [Handle, Title, VariantSku];

    /// <summary>Gets the columns every accepted file must contain, in the order they are reported.</summary>
    public static IReadOnlyList<string> RequiredColumns => s_requiredHeaders;

    /// <summary>Returns whether the import reads the column with this header. Matching trims and ignores case.</summary>
    /// <param name="header">The header text as it appears in the file.</param>
    public static bool IsRetained(string header)
    {
        ArgumentNullException.ThrowIfNull(header);
        return s_retainedHeaders.Contains(header.Trim());
    }

    /// <summary>
    /// Returns whether the header has the form "Name (product.metafields.namespace.key)" or
    /// "Name (variant.metafields.namespace.key)". Matching trims and ignores case.
    /// </summary>
    /// <param name="header">The header text as it appears in the file.</param>
    public static bool IsMetafield(string header)
    {
        ArgumentNullException.ThrowIfNull(header);
        return MetafieldPattern().IsMatch(header.Trim());
    }

    /// <summary>Returns the header in the form used to compare column names: trimmed, case ignored.</summary>
    /// <param name="header">The header text as it appears in the file.</param>
    public static string Normalize(string header)
    {
        ArgumentNullException.ThrowIfNull(header);
        return header.Trim().ToUpperInvariant();
    }

    [GeneratedRegex(@"^.+\((?:product|variant)\.metafields\.[^.()]+\.[^()]+\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MetafieldPattern();
}
