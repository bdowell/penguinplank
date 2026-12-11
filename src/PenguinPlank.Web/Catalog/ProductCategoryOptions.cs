using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>Builds the Category filter options of the Products page (requirement 5.3).</summary>
public static class ProductCategoryOptions
{
    /// <summary>The option and group name for products without a category.</summary>
    public const string Uncategorized = "Uncategorized";

    /// <summary>Returns the categories that have at least one product.</summary>
    /// <param name="products">The products to read categories from.</param>
    /// <returns>
    /// The distinct trimmed categories (ignoring case, first spelling kept) sorted by name ignoring case, followed by
    /// <see cref="Uncategorized"/> when any product has a blank or missing category.
    /// </returns>
    public static IReadOnlyList<string> From(IEnumerable<ProductResponse> products)
    {
        ArgumentNullException.ThrowIfNull(products);

        bool hasUncategorized = false;
        List<string> categories = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (ProductResponse product in products)
        {
            if (string.IsNullOrWhiteSpace(product.Category))
            {
                hasUncategorized = true;
                continue;
            }

            string trimmed = product.Category.Trim();
            if (seen.Add(trimmed))
            {
                categories.Add(trimmed);
            }
        }

        categories.Sort(StringComparer.OrdinalIgnoreCase);
        if (hasUncategorized)
        {
            categories.Add(Uncategorized);
        }

        return categories;
    }
}
