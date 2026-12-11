using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Operations;

/// <summary>Builds the wood badges shown for a variant's recorded composition.</summary>
public static class WoodBadgeBuilder
{
    /// <summary>The number of badges shown before the rest are counted as overflow.</summary>
    public const int MaximumVisibleBadges = 3;

    private static readonly string[] s_fixedSpeciesWords = ["Cherry", "Walnut", "Maple"];

    /// <summary>Builds the badge set from the recorded composition only.</summary>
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
        return Build(composition, names, variantName: null);
    }

    /// <summary>Builds the badge set, falling back to the variant name when no recorded wood yields a badge.</summary>
    /// <param name="composition">The variant's wood composition.</param>
    /// <param name="names">Known species names by identifier.</param>
    /// <param name="variantName">The variant name, or <see langword="null"/>.</param>
    /// <returns>
    /// The badges of the recorded composition when it yields at least one. Otherwise one badge per species word
    /// found as a whole word in the variant name (case-insensitive, once each, in order of position). The species
    /// words are the last alphabetic word of each lookup species name, without any parenthesized grade, plus
    /// Cherry, Walnut and Maple.
    /// </returns>
    public static WoodBadgeSet Build(
        IReadOnlyList<WoodComponentContract> composition,
        IReadOnlyDictionary<Guid, WoodSpeciesName> names,
        string? variantName)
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

        if (badges.Count == 0)
        {
            badges = DeriveFromName(names, variantName);
        }

        return new WoodBadgeSet(
            badges.Take(MaximumVisibleBadges).ToList(),
            Math.Max(0, badges.Count - MaximumVisibleBadges));
    }

    private static List<WoodBadge> DeriveFromName(IReadOnlyDictionary<Guid, WoodSpeciesName> names, string? variantName)
    {
        if (string.IsNullOrWhiteSpace(variantName))
        {
            return [];
        }

        Dictionary<string, List<Guid>> speciesByWord = new(StringComparer.OrdinalIgnoreCase);
        foreach (string fixedWord in s_fixedSpeciesWords)
        {
            speciesByWord[fixedWord] = [];
        }

        foreach (WoodSpeciesName species in names.Values)
        {
            string? word = SpeciesWord(species.Name);
            if (word is null)
            {
                continue;
            }

            if (!speciesByWord.TryGetValue(word, out List<Guid>? ids))
            {
                ids = [];
                speciesByWord[word] = ids;
            }

            ids.Add(species.Id);
        }

        List<WoodBadge> badges = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (string word in Words(variantName))
        {
            if (!speciesByWord.TryGetValue(word, out List<Guid>? ids) || !seen.Add(word))
            {
                continue;
            }

            string title = TitleCase(word);
            badges.Add(new WoodBadge(ids.Count == 1 ? ids[0] : Guid.Empty, title, WoodTint.For(title)));
        }

        return badges;
    }

    // The last alphabetic word of a species name, ignoring a parenthesized grade such as (4/4 FAS).
    private static string? SpeciesWord(string speciesName)
    {
        if (string.IsNullOrWhiteSpace(speciesName))
        {
            return null;
        }

        int open = speciesName.IndexOf('(', StringComparison.Ordinal);
        string text = open >= 0 ? speciesName[..open] : speciesName;
        string? last = null;
        foreach (string word in Words(text))
        {
            last = word;
        }

        return last;
    }

    private static string TitleCase(string word)
    {
        return char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant();
    }

    // Runs of letters; every other character separates words.
    private static IEnumerable<string> Words(string text)
    {
        int start = -1;
        for (int i = 0; i < text.Length; i++)
        {
            bool isLetter = char.IsLetter(text[i]);
            if (isLetter && start < 0)
            {
                start = i;
            }
            else if (!isLetter && start >= 0)
            {
                yield return text[start..i];
                start = -1;
            }
        }

        if (start >= 0)
        {
            yield return text[start..];
        }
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
