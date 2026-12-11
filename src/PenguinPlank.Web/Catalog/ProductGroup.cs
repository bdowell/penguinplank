using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>The products of one category shown under a header when grouping is on.</summary>
/// <param name="Key">The stable group key: the upper-case trimmed category, or empty for products without one.</param>
/// <param name="Name">The header text: the first spelling seen, or "Uncategorized".</param>
/// <param name="Products">The group's products in input order.</param>
public sealed record ProductGroup(string Key, string Name, IReadOnlyList<ProductResponse> Products);
