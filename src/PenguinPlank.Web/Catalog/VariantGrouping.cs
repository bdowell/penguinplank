using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>Groups variants by product for the Variants page (requirement 5.2).</summary>
public static class VariantGrouping
{
    /// <summary>The header of a group whose product name is not known.</summary>
    public const string UnknownProduct = "Unknown product";

    /// <summary>Groups <paramref name="variants"/> by product.</summary>
    /// <param name="variants">The variants to group.</param>
    /// <param name="productNames">The product names by product identifier.</param>
    /// <returns>
    /// One group per product, sorted by trimmed product name ignoring case, with the groups whose name is missing or blank
    /// named <see cref="UnknownProduct"/> last. Variants keep their input order within a group.
    /// </returns>
    public static IReadOnlyList<VariantGroup> Group(
        IEnumerable<VariantResponse> variants,
        IReadOnlyDictionary<Guid, string> productNames)
    {
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(productNames);

        return variants
            .GroupBy(variant => variant.ProductId)
            .Select(group => (Group: group, Name: NameOf(group.Key, productNames)))
            .OrderBy(entry => entry.Name is null ? 1 : 0)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(entry => new VariantGroup(entry.Group.Key, entry.Name ?? UnknownProduct, entry.Group.ToList()))
            .ToList();
    }

    private static string? NameOf(Guid productId, IReadOnlyDictionary<Guid, string> productNames) =>
        productNames.TryGetValue(productId, out string? name) && !string.IsNullOrWhiteSpace(name) ? name.Trim() : null;
}
