namespace PenguinPlank.Web.Shell;

/// <summary>One page of a section, shown as a tab above the section's content.</summary>
/// <param name="Label">The visible label.</param>
/// <param name="Href">The relative route the tab opens.</param>
/// <param name="Prefixes">The routes that make this tab current, including its child and detail pages.</param>
/// <param name="OwnerOnly">Whether only the owner is shown the tab.</param>
public sealed record NavigationTab(string Label, string Href, IReadOnlyList<string> Prefixes, bool OwnerOnly = false);

/// <summary>One sidebar entry and the pages it groups.</summary>
/// <param name="Label">The visible label.</param>
/// <param name="Href">The relative route the sidebar link opens.</param>
/// <param name="Prefixes">The routes that make this entry current, including its child and detail pages.</param>
/// <param name="OwnerOnly">Whether only the owner is shown the entry.</param>
/// <param name="ExactOnly">Whether only the exact route counts, which keeps the home page from matching everything.</param>
/// <param name="Tabs">The section's pages; a section with fewer than two shows no tab strip.</param>
public sealed record NavigationSection(
    string Label,
    string Href,
    IReadOnlyList<string> Prefixes,
    bool OwnerOnly = false,
    bool ExactOnly = false,
    IReadOnlyList<NavigationTab>? Tabs = null)
{
    /// <summary>Gets the section's pages, empty when it has none.</summary>
    public IReadOnlyList<NavigationTab> Tabs { get; init; } = Tabs ?? [];
}
