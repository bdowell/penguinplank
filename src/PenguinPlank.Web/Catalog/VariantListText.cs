using System.Globalization;

namespace PenguinPlank.Web.Catalog;

/// <summary>Text of the Variants page filter summary and group headers (requirements 4.4 and 5.2).</summary>
public static class VariantListText
{
    /// <summary>Returns "Showing N of M variants", or "Showing N variants" when the total is unknown.</summary>
    /// <param name="shown">The number of matching variants.</param>
    /// <param name="total">The number of variants without search or archived filter, or <see langword="null"/> when unknown.</param>
    /// <returns>The summary text.</returns>
    public static string Summary(int shown, int? total) => total is { } all
        ? string.Create(CultureInfo.InvariantCulture, $"Showing {shown} of {all} {Variants(all)}")
        : string.Create(CultureInfo.InvariantCulture, $"Showing {shown} {Variants(shown)}");

    /// <summary>Returns the group header text, for example "Walnut board · 3 variants" or "Coaster · 1 variant".</summary>
    /// <param name="name">The product name.</param>
    /// <param name="count">The number of variants in the group.</param>
    /// <returns>The header text.</returns>
    public static string GroupHeader(string name, int count) =>
        string.Create(CultureInfo.InvariantCulture, $"{name} \u00B7 {count} {Variants(count)}");

    private static string Variants(int count) => count == 1 ? "variant" : "variants";
}
