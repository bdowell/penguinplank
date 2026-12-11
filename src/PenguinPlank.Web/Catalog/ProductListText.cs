using System.Globalization;

namespace PenguinPlank.Web.Catalog;

/// <summary>Text of the Products page filter summary and group headers (requirements 5.6 and 6.2).</summary>
public static class ProductListText
{
    /// <summary>Returns "Showing N of M products", or "Showing N products" when the total is unknown.</summary>
    /// <param name="shown">The number of matching products.</param>
    /// <param name="total">The number of products without search or category filter, or <see langword="null"/> when unknown.</param>
    /// <returns>The summary text.</returns>
    public static string Summary(long shown, long? total) => total is { } all
        ? string.Create(CultureInfo.InvariantCulture, $"Showing {shown} of {all} {Products(all)}")
        : string.Create(CultureInfo.InvariantCulture, $"Showing {shown} {Products(shown)}");

    /// <summary>Returns the group header text, for example "Cutting boards · 3 products" or "Trivets · 1 product".</summary>
    /// <param name="name">The group name.</param>
    /// <param name="count">The number of products in the group.</param>
    /// <returns>The header text.</returns>
    public static string GroupHeader(string name, int count) =>
        string.Create(CultureInfo.InvariantCulture, $"{name} \u00B7 {count} {Products(count)}");

    private static string Products(long count) => count == 1 ? "product" : "products";
}
