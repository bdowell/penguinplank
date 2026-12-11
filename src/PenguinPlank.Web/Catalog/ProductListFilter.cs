using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Catalog;

/// <summary>The search and filters applied to the Products page (requirements 5.1 to 5.6).</summary>
/// <param name="Search">The applied search text, or <see langword="null"/>.</param>
/// <param name="Category">
/// The chosen category: empty or <see langword="null"/> for all categories, <see cref="ProductCategoryOptions.Uncategorized"/>
/// for products without one, or a category name.
/// </param>
/// <param name="IncludeArchived">Whether archived products are included.</param>
public sealed record ProductListFilter(string? Search, string? Category, bool IncludeArchived)
{
    /// <summary>Gets a value indicating whether any search or filter differs from the default list.</summary>
    public bool IsActive => !string.IsNullOrWhiteSpace(Search) || !string.IsNullOrWhiteSpace(Category) || IncludeArchived;

    /// <summary>
    /// Gets a value indicating whether only products without a category are wanted. The server cannot filter on a blank
    /// category, so the page reads every matching product and applies <see cref="Apply"/> on the client.
    /// </summary>
    public bool IsUncategorized => string.Equals(Category, ProductCategoryOptions.Uncategorized, StringComparison.Ordinal);

    /// <summary>Builds the server query for one page; a named category uses the server <c>Category</c> filter.</summary>
    /// <param name="paging">The page to read.</param>
    /// <returns>The query.</returns>
    public ProductListQuery ToQuery(PagingOptions paging) => new()
    {
        Search = string.IsNullOrWhiteSpace(Search) ? null : Search,
        Category = IsUncategorized || string.IsNullOrWhiteSpace(Category) ? null : Category,
        IncludeArchived = IncludeArchived,
        Paging = paging,
    };

    /// <summary>Applies the part of the filter the server cannot: keeps only blank-category products for "Uncategorized".</summary>
    /// <param name="products">The products the server returned for <see cref="ToQuery"/>.</param>
    /// <returns>The matching products in input order.</returns>
    public IReadOnlyList<ProductResponse> Apply(IReadOnlyList<ProductResponse> products)
    {
        ArgumentNullException.ThrowIfNull(products);
        return IsUncategorized
            ? products.Where(product => string.IsNullOrWhiteSpace(product.Category)).ToList()
            : products;
    }
}
