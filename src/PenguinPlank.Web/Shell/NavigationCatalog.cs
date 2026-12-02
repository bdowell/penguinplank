namespace PenguinPlank.Web.Shell;

/// <summary>Decides which navigation entries a role may see (requirement A5 7.1).</summary>
/// <remarks>
/// Hiding an entry is a usability aid only; the API remains the authority for authorization.
/// Every Phase B area is visible to Staff and Owner; Owner-only operations inside those areas
/// (stock adjustment, allocation, variance resolution, sale reversal) are controls shown only to Owner
/// sessions and enforced by the server (requirement B5 16.9).
/// </remarks>
public static class NavigationCatalog
{
    /// <summary>The role string that grants owner-only areas.</summary>
    public const string OwnerRole = "Owner";

    /// <summary>The route of the Products &amp; Stock entry (catalog views are delivered separately).</summary>
    public const string ProductsRoute = "catalog/products";

    /// <summary>The route of the Phase B stock balances and movements entry.</summary>
    public const string StockRoute = "stock";

    /// <summary>The route of the Phase B Events entry.</summary>
    public const string EventsRoute = "events";

    /// <summary>The route of the Phase B sales entry.</summary>
    public const string SalesRoute = "sales";

    /// <summary>The route of the Phase B item lookup entry.</summary>
    public const string LookupRoute = "lookup";

    private static readonly NavigationItem[] s_commonItems =
    [
        new("Dashboard", string.Empty),
        new("Products & Stock", ProductsRoute),
        new("Stock", StockRoute, IsPlaceholder: true),
        new("Workshop", "workshop", IsPlaceholder: true),
        new("Markets", "markets", IsPlaceholder: true),
        new("Events", EventsRoute, IsPlaceholder: true),
        new("Sales", SalesRoute, IsPlaceholder: true),
        new("Lookup", LookupRoute, IsPlaceholder: true),
        new("Costing", "costing", IsPlaceholder: true),
        new("Photos & Listings", "photos-listings", IsPlaceholder: true),
        new("Wholesale", "wholesale", IsPlaceholder: true),
    ];

    /// <summary>The owner-only catalog import entry, shown directly after Products &amp; Stock.</summary>
    private static readonly NavigationItem s_importCatalogItem = new("Import catalog", "catalog/import");

    private static readonly NavigationItem[] s_ownerItems =
    [
        new("Integrations", "integrations", IsPlaceholder: true),
        new("Settings", "settings", IsPlaceholder: true),
    ];

    /// <summary>Gets the navigation entries for a role.</summary>
    /// <param name="role">The actor's role string; <see langword="null"/> yields no entries.</param>
    /// <returns>The visible entries in display order.</returns>
    public static IReadOnlyList<NavigationItem> GetItems(string? role)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return [];
        }

        if (!IsOwner(role))
        {
            return s_commonItems;
        }

        int productsIndex = Array.FindIndex(s_commonItems, item => item.Href == ProductsRoute);
        return
        [
            .. s_commonItems[..(productsIndex + 1)],
            s_importCatalogItem,
            .. s_commonItems[(productsIndex + 1)..],
            .. s_ownerItems,
        ];
    }

    /// <summary>Determines whether a role string denotes the owner.</summary>
    /// <param name="role">The role string.</param>
    /// <returns><see langword="true"/> for the Owner role.</returns>
    public static bool IsOwner(string? role) =>
        string.Equals(role, OwnerRole, StringComparison.Ordinal);
}
