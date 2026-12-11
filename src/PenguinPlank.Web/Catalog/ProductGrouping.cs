using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>Groups products by category for the Products page (requirement 6.2).</summary>
public static class ProductGrouping
{
    /// <summary>The group key of products without a category.</summary>
    public const string UncategorizedKey = "";

    /// <summary>Groups <paramref name="products"/> by trimmed category, ignoring case.</summary>
    /// <param name="products">The products to group.</param>
    /// <returns>
    /// One group per category, sorted by name ignoring case, with the blank-category group named
    /// <see cref="ProductCategoryOptions.Uncategorized"/> last. Products keep their input order within a group.
    /// </returns>
    public static IReadOnlyList<ProductGroup> Group(IEnumerable<ProductResponse> products)
    {
        ArgumentNullException.ThrowIfNull(products);

        return products
            .GroupBy(product => KeyOf(product.Category), StringComparer.Ordinal)
            .Select(group => new ProductGroup(
                group.Key,
                group.Key.Length == 0 ? ProductCategoryOptions.Uncategorized : (group.First().Category ?? string.Empty).Trim(),
                group.ToList()))
            .OrderBy(group => group.Key.Length == 0 ? 1 : 0)
            .ThenBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string KeyOf(string? category) =>
        string.IsNullOrWhiteSpace(category) ? UncategorizedKey : category.Trim().ToUpperInvariant();
}
