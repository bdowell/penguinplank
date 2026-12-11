using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Operations;

/// <summary>Builds the wood badges shown for a variant's recorded composition.</summary>
public static class WoodBadgeBuilder
{
    /// <summary>The number of badges shown before the rest are counted as overflow.</summary>
    public const int MaximumVisibleBadges = 3;

    /// <summary>Builds the badge set.</summary>
    /// <param name="composition">The variant's wood composition.</param>
    /// <param name="names">Known species names by identifier.</param>
    /// <returns>
    /// One badge per distinct species with a known, non-blank name, ordered by proportion
    /// (largest first, unquantified last), then name, then identifier. A repeated species keeps its
    /// largest proportion.
    /// </returns>
    public static WoodBadgeSet Build(
        IReadOnlyList<WoodComponentContract> composition,
        IReadOnlyDictionary<Guid, WoodSpeciesName> names)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(names);

        List<WoodBadge> badges = composition
            .GroupBy(component => component.WoodSpeciesId)
            .Select(group => (Id: group.Key, Proportion: LargestProportion(group)))
            .Where(entry => names.TryGetValue(entry.Id, out WoodSpeciesName? name) && !string.IsNullOrWhiteSpace(name.Name))
            .Select(entry => (entry.Proportion, Species: names[entry.Id]))
            .OrderBy(entry => entry.Proportion is null ? 1 : 0)
            .ThenByDescending(entry => entry.Proportion ?? 0m)
            .ThenBy(entry => entry.Species.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Species.Id)
            .Select(entry => new WoodBadge(entry.Species.Id, entry.Species.Name.Trim(), WoodTint.For(entry.Species.Name)))
            .ToList();

        return new WoodBadgeSet(
            badges.Take(MaximumVisibleBadges).ToList(),
            Math.Max(0, badges.Count - MaximumVisibleBadges));
    }

    private static decimal? LargestProportion(IEnumerable<WoodComponentContract> components)
    {
        decimal? largest = null;
        foreach (WoodComponentContract component in components)
        {
            if (component.Proportion is decimal value && (largest is null || value > largest))
            {
                largest = value;
            }
        }

        return largest;
    }
}
