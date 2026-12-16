namespace PenguinPlank.Web.Shell;

/// <summary>Decides which navigation sections a role may see and which section and tab a route belongs to (requirement A5 7.1).</summary>
/// <remarks>
/// The sidebar is single-level: one entry per section. A section with several pages shows them as tabs above its content,
/// and the tabs are chosen from the same table so the sidebar and the tabs can never disagree about where a page lives.
/// Hiding an entry is a usability aid only; the API and each page's own owner check remain the authority.
/// </remarks>
public static class NavigationCatalog
{
    /// <summary>The role string that grants owner-only areas.</summary>
    public const string OwnerRole = "Owner";

    /// <summary>The route of the Products tab, where the catalog import is started.</summary>
    public const string CatalogRoute = "catalog/products";

    /// <summary>The route of the catalog import workflow.</summary>
    public const string ImportRoute = "catalog/import";

    /// <summary>The route of the unified Orders screen.</summary>
    public const string OrdersRoute = "orders";

    /// <summary>The route of Order Planning.</summary>
    public const string OrderPlanningRoute = "order-planning";

    /// <summary>The route of the recipe editor.</summary>
    public const string RecipesRoute = "workshop/recipes";

    /// <summary>The route of the wood types list.</summary>
    public const string WoodTypesRoute = "workshop/wood-types";

    /// <summary>The route of the Events section.</summary>
    public const string EventsRoute = "events";

    /// <summary>The route of the social Content Planner.</summary>
    public const string ContentPlannerRoute = "marketing/content-planner";

    /// <summary>The route of Expenses.</summary>
    public const string ExpensesRoute = "expenses";

    private static readonly NavigationSection[] s_sections =
    [
        new("Dashboard", string.Empty, [string.Empty], ExactOnly: true),
        new("Orders", OrdersRoute, [OrdersRoute], OwnerOnly: true),
        new("Order Planning", OrderPlanningRoute, [OrderPlanningRoute], OwnerOnly: true),
        new("Products", CatalogRoute, ["catalog", "stock"], Tabs:
        [
            new("Products", CatalogRoute, [CatalogRoute, ImportRoute, "catalog/pieces"]),
            new("Variants", "catalog/variants", ["catalog/variants"]),
            new("Inventory", "stock", ["stock"]),
        ]),
        new("Workshop", "workshop", ["workshop"], Tabs:
        [
            new("Production", "workshop", ["workshop"]),
            new("Workflows", "workshop/workflows", ["workshop/workflows"]),
            new("Wood Types", WoodTypesRoute, [WoodTypesRoute], OwnerOnly: true),
            new("Recipes", RecipesRoute, [RecipesRoute], OwnerOnly: true),
        ]),
        new("Events", EventsRoute, [EventsRoute, "markets"]),
        new("Sales", "sales", ["sales", "wholesale"], Tabs:
        [
            new("Sales", "sales", ["sales"]),
            new("Wholesale", "wholesale", ["wholesale"]),
        ]),
        new("Marketing", ContentPlannerRoute, ["marketing"], OwnerOnly: true, Tabs:
        [
            new("Content Planner", ContentPlannerRoute, [ContentPlannerRoute]),
        ]),
        new("Expenses", ExpensesRoute, [ExpensesRoute], OwnerOnly: true),
        new("Settings", "settings", ["settings", "integrations"], OwnerOnly: true, Tabs:
        [
            new("Business Preferences", "settings", ["settings"]),
            new("Integrations", "integrations", ["integrations"]),
        ]),
    ];

    /// <summary>Gets the sidebar sections for a role, in display order.</summary>
    /// <param name="role">The actor's role string; <see langword="null"/> yields no sections.</param>
    /// <returns>The visible sections, each with only the tabs the role may open.</returns>
    public static IReadOnlyList<NavigationSection> GetSections(string? role)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return [];
        }

        bool owner = IsOwner(role);
        return
        [
            .. s_sections
                .Where(section => owner || !section.OwnerOnly)
                .Select(section => section with { Tabs = [.. section.Tabs.Where(tab => owner || !tab.OwnerOnly)] }),
        ];
    }

    /// <summary>Finds the section a route belongs to, so the sidebar can highlight it on child and detail pages.</summary>
    /// <param name="sections">The visible sections.</param>
    /// <param name="path">The current path, with or without a query string or leading slash.</param>
    /// <returns>The owning section, or <see langword="null"/> when the route belongs to none.</returns>
    public static NavigationSection? FindSection(IReadOnlyList<NavigationSection> sections, string path)
    {
        ArgumentNullException.ThrowIfNull(sections);
        string normalized = NormalizePath(path);
        return sections
            .Select(section => (Section: section, Length: BestMatch(section.Prefixes, normalized, section.ExactOnly)))
            .Where(candidate => candidate.Length >= 0)
            .OrderByDescending(candidate => candidate.Length)
            .Select(candidate => candidate.Section)
            .FirstOrDefault();
    }

    /// <summary>Finds the tab a route belongs to within its section. The most specific route wins.</summary>
    /// <param name="section">The section.</param>
    /// <param name="path">The current path.</param>
    /// <returns>The matching tab, or <see langword="null"/> when none matches.</returns>
    public static NavigationTab? FindTab(NavigationSection section, string path)
    {
        ArgumentNullException.ThrowIfNull(section);
        string normalized = NormalizePath(path);
        return section.Tabs
            .Select(tab => (Tab: tab, Length: BestMatch(tab.Prefixes, normalized, exactOnly: false)))
            .Where(candidate => candidate.Length >= 0)
            .OrderByDescending(candidate => candidate.Length)
            .Select(candidate => candidate.Tab)
            .FirstOrDefault();
    }

    /// <summary>Reduces a path or URL to a lower-case route without query, fragment or surrounding slashes.</summary>
    /// <param name="path">The path to normalize.</param>
    /// <returns>The normalized route; empty for the home page.</returns>
    public static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        int end = path.IndexOfAny(['?', '#']);
        string route = end >= 0 ? path[..end] : path;
        return route.Trim('/').ToLowerInvariant();
    }

    /// <summary>Determines whether a role string denotes the owner.</summary>
    /// <param name="role">The role string.</param>
    /// <returns><see langword="true"/> for the Owner role.</returns>
    public static bool IsOwner(string? role) =>
        string.Equals(role, OwnerRole, StringComparison.Ordinal);

    // Returns the length of the longest prefix that is the whole route or a whole leading segment run, or -1 for no match.
    private static int BestMatch(IReadOnlyList<string> prefixes, string route, bool exactOnly)
    {
        int best = -1;
        foreach (string prefix in prefixes)
        {
            bool matches = prefix.Length == 0
                ? route.Length == 0
                : route == prefix || (!exactOnly && route.StartsWith(prefix + "/", StringComparison.Ordinal));
            if (matches && prefix.Length > best)
            {
                best = prefix.Length;
            }
        }

        return best;
    }
}
