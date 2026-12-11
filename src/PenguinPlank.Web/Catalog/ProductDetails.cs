using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.Web.Catalog;

/// <summary>Builds the per-product variant summary and wood pills from all variants (requirements 3.1 and 4.1 to 4.3).</summary>
public static class ProductDetails
{
    /// <summary>The detail of a product without counted variants.</summary>
    public static ProductDetail NoVariants { get; } =
        new(VariantSummaryText.NoVariantsText, new WoodBadgeSet([], 0));

    /// <summary>Builds the detail of every product that has at least one variant.</summary>
    /// <param name="variants">All variants, of any product.</param>
    /// <param name="speciesById">Known wood species names by identifier.</param>
    /// <param name="includeArchived">Whether archived variants are counted; otherwise only active ones are.</param>
    /// <returns>
    /// One detail per product identifier found in <paramref name="variants"/>. A product absent from the result has
    /// no variants; use <see cref="NoVariants"/> for it. The wood pills are the union of each counted variant's
    /// <see cref="WoodBadgeBuilder"/> badges (with the name fallback), deduplicated by name ignoring case, ordered
    /// by how many counted variants use the wood (most first) then name, and capped at
    /// <see cref="WoodBadgeBuilder.MaximumVisibleBadges"/> with the rest counted as overflow.
    /// </returns>
    public static IReadOnlyDictionary<Guid, ProductDetail> Build(
        IReadOnlyList<VariantResponse> variants,
        IReadOnlyDictionary<Guid, WoodSpeciesName> speciesById,
        bool includeArchived)
    {
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(speciesById);

        return variants
            .GroupBy(variant => variant.ProductId)
            .ToDictionary(
                group => group.Key,
                group => BuildOne(
                    group.Where(variant => includeArchived || variant.IsActive).ToList(),
                    speciesById));
    }

    private static ProductDetail BuildOne(
        List<VariantResponse> counted,
        IReadOnlyDictionary<Guid, WoodSpeciesName> speciesById)
    {
        return new ProductDetail(VariantSummaryText.For(counted), WoodUnion(counted, speciesById));
    }

    private static WoodBadgeSet WoodUnion(
        List<VariantResponse> counted,
        IReadOnlyDictionary<Guid, WoodSpeciesName> speciesById)
    {
        Dictionary<string, (WoodBadge Badge, int Uses)> byName = new(StringComparer.OrdinalIgnoreCase);
        foreach (VariantResponse variant in counted)
        {
            WoodBadgeSet set = WoodBadgeBuilder.Build(variant.WoodComposition, speciesById, variant.Name);
            HashSet<string> seenInVariant = new(StringComparer.OrdinalIgnoreCase);
            foreach (WoodBadge badge in set.Visible)
            {
                if (!seenInVariant.Add(badge.Name))
                {
                    continue;
                }

                byName[badge.Name] = byName.TryGetValue(badge.Name, out (WoodBadge Badge, int Uses) entry)
                    ? (entry.Badge, entry.Uses + 1)
                    : (badge, 1);
            }
        }

        List<WoodBadge> ordered = byName.Values
            .OrderByDescending(entry => entry.Uses)
            .ThenBy(entry => entry.Badge.Name, StringComparer.OrdinalIgnoreCase)
            .Select(entry => entry.Badge)
            .ToList();

        return new WoodBadgeSet(
            ordered.Take(WoodBadgeBuilder.MaximumVisibleBadges).ToList(),
            Math.Max(0, ordered.Count - WoodBadgeBuilder.MaximumVisibleBadges));
    }
}
