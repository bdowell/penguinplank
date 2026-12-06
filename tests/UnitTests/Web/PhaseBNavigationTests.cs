using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Web.Layout;
using PenguinPlank.Web.Pages.Catalog;
using PenguinPlank.Web.Pages.Costing;
using PenguinPlank.Web.Shell;
using LegacyCosting = PenguinPlank.Web.Pages.Placeholders.Costing;
namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// The single-level sidebar and its section tabs: every earlier destination keeps a home, active states follow the route
/// (including child and detail pages), and old addresses still answer.
/// </summary>
public sealed class PhaseBNavigationTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    private static NavigationSection Section(string role, string label) =>
        NavigationCatalog.GetSections(role).Single(section => section.Label == label);

    private static string[] Routes(Type page) =>
        [.. page.GetCustomAttributes(typeof(RouteAttribute), inherit: false).Cast<RouteAttribute>().Select(route => route.Template)];

    [Fact]
    public void GetSections_Owner_TabsGroupEveryEarlierDestination()
    {
        Assert.Equal(["Catalog", "Inventory", "Photos & Listings", "Lookup"], Section("Owner", "Products").Tabs.Select(tab => tab.Label));
        Assert.Equal(["Production", "Workflows", "Wood Types", "Recipes"], Section("Owner", "Workshop").Tabs.Select(tab => tab.Label));
        Assert.Equal(["Sales", "Wholesale"], Section("Owner", "Sales").Tabs.Select(tab => tab.Label));
        Assert.Equal(["Business Preferences", "Integrations"], Section("Owner", "Settings").Tabs.Select(tab => tab.Label));
        Assert.Empty(Section("Owner", "Events").Tabs);
        Assert.Empty(Section("Owner", "Expenses").Tabs);
    }

    [Fact]
    public void GetSections_Staff_HidesOwnerOnlyTabs()
    {
        Assert.Equal(["Production", "Workflows"], Section("Staff", "Workshop").Tabs.Select(tab => tab.Label));
    }

    [Fact]
    public void GetSections_AnyRole_HasNoSeparateMarketsEntryBecauseEventsCoversMarkets()
    {
        string[] labels = [.. NavigationCatalog.GetSections("Owner").Select(section => section.Label)];

        Assert.DoesNotContain("Markets", labels);
        Assert.Contains("Events", labels);
        Assert.Equal("events", NavigationCatalog.FindSection(NavigationCatalog.GetSections("Owner"), "/markets")!.Href);
    }

    [Fact]
    public void EventList_StillAnswersTheOldMarketsAddress()
    {
        Assert.Contains("/events", Routes(typeof(PenguinPlank.Web.Pages.Markets.EventList)));
        Assert.Contains("/markets", Routes(typeof(PenguinPlank.Web.Pages.Markets.EventList)));
    }

    [Theory]
    [InlineData(typeof(OrderPlanningPage), "/order-planning")]
    [InlineData(typeof(WoodTypesPage), "/workshop/wood-types")]
    [InlineData(typeof(RecipesPage), "/workshop/recipes")]
    [InlineData(typeof(LegacyCosting), "/costing")]
    [InlineData(typeof(PenguinPlank.Web.Pages.Expenses), "/expenses")]
    public void Pages_AnswerTheirRoutes(Type page, string route) => Assert.Contains(route, Routes(page));

    [Theory]
    [InlineData("", "Dashboard")]
    [InlineData("order-planning", "Order Planning")]
    [InlineData("catalog/products", "Products")]
    [InlineData("catalog/variants/0b6c1f9e-0000-0000-0000-000000000000", "Products")]
    [InlineData("catalog/import", "Products")]
    [InlineData("stock", "Products")]
    [InlineData("lookup", "Products")]
    [InlineData("photos-listings", "Products")]
    [InlineData("workshop", "Workshop")]
    [InlineData("workshop/workflows/new", "Workshop")]
    [InlineData("workshop/recipes?variantId=abc", "Workshop")]
    [InlineData("workshop/wood-types", "Workshop")]
    [InlineData("events/0b6c1f9e-0000-0000-0000-000000000000/packing", "Events")]
    [InlineData("markets", "Events")]
    [InlineData("sales", "Sales")]
    [InlineData("wholesale", "Sales")]
    [InlineData("expenses", "Expenses")]
    [InlineData("settings", "Settings")]
    [InlineData("integrations", "Settings")]
    public void FindSection_Route_HighlightsTheOwningEntry(string route, string expected)
    {
        NavigationSection? found = NavigationCatalog.FindSection(NavigationCatalog.GetSections("Owner"), route);

        Assert.Equal(expected, found?.Label);
    }

    [Theory]
    [InlineData("catalogue")]
    [InlineData("events-archive")]
    [InlineData("stockroom")]
    public void FindSection_LookalikePrefix_MatchesNothing(string route) =>
        Assert.Null(NavigationCatalog.FindSection(NavigationCatalog.GetSections("Owner"), route));

    [Fact]
    public void FindSection_HomePage_IsOnlyTheDashboard() =>
        Assert.Equal("Dashboard", NavigationCatalog.FindSection(NavigationCatalog.GetSections("Owner"), "/")!.Label);

    [Theory]
    [InlineData("workshop", "Production")]
    [InlineData("workshop/workflows", "Workflows")]
    [InlineData("workshop/workflows/new", "Workflows")]
    [InlineData("workshop/wood-types", "Wood Types")]
    [InlineData("workshop/recipes", "Recipes")]
    public void FindTab_Route_PicksTheMostSpecificTab(string route, string expected) =>
        Assert.Equal(expected, NavigationCatalog.FindTab(Section("Owner", "Workshop"), route)?.Label);

    [Theory]
    [InlineData("catalog/import", "Catalog")]
    [InlineData("catalog/variants/new", "Catalog")]
    [InlineData("stock", "Inventory")]
    [InlineData("lookup", "Lookup")]
    public void FindTab_ProductsRoutes_StayOnTheirTab(string route, string expected) =>
        Assert.Equal(expected, NavigationCatalog.FindTab(Section("Owner", "Products"), route)?.Label);

    [Fact]
    public void NavMenu_Owner_RendersTheEightLinksAndMarksTheCurrentPage()
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo("workshop/recipes?variantId=x");

        IRenderedComponent<NavMenu> menu = _context.Render<NavMenu>(
            parameters => parameters.Add(p => p.Sections, NavigationCatalog.GetSections("Owner")));

        string[] links = [.. menu.FindAll("nav a.nav-link").Select(a => a.TextContent.Trim())];
        Assert.Equal(["Dashboard", "Order Planning", "Products", "Workshop", "Events", "Sales", "Expenses", "Settings"], links);
        AngleSharp.Dom.IElement active = Assert.Single(menu.FindAll("nav a.nav-link.active"));
        Assert.Equal("Workshop", active.TextContent.Trim());
        Assert.Equal("true", active.GetAttribute("aria-current"));
        Assert.Equal("order-planning", menu.FindAll("nav a.nav-link").Single(a => a.TextContent.Trim() == "Order Planning").GetAttribute("href"));
    }

    [Fact]
    public void NavMenu_OnASectionsOwnPage_MarksItAriaCurrentPage()
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo("expenses");

        IRenderedComponent<NavMenu> menu = _context.Render<NavMenu>(
            parameters => parameters.Add(p => p.Sections, NavigationCatalog.GetSections("Owner")));

        Assert.Equal("page", menu.Find("nav a.nav-link.active").GetAttribute("aria-current"));
    }

    [Fact]
    public void NavMenu_Staff_RendersNoOwnerEntries()
    {
        IRenderedComponent<NavMenu> menu = _context.Render<NavMenu>(
            parameters => parameters.Add(p => p.Sections, NavigationCatalog.GetSections("Staff")));

        string[] links = [.. menu.FindAll("nav a.nav-link").Select(a => a.TextContent.Trim())];
        Assert.Equal(["Dashboard", "Products", "Workshop", "Events", "Sales"], links);
    }

    [Fact]
    public void NavMenu_AfterNavigating_MovesTheActiveHighlight()
    {
        NavigationManager navigation = _context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("sales");
        IRenderedComponent<NavMenu> menu = _context.Render<NavMenu>(
            parameters => parameters.Add(p => p.Sections, NavigationCatalog.GetSections("Owner")));
        Assert.Equal("Sales", menu.Find("nav a.nav-link.active").TextContent.Trim());

        navigation.NavigateTo("stock");

        Assert.Equal("Products", menu.Find("nav a.nav-link.active").TextContent.Trim());
    }

    [Fact]
    public void SectionTabs_OnAWorkshopDetailPage_ShowsTabsWithTheRightOneCurrent()
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo("workshop/workflows/new");

        IRenderedComponent<SectionTabs> tabs = _context.Render<SectionTabs>(
            parameters => parameters.Add(p => p.Sections, NavigationCatalog.GetSections("Owner")));

        Assert.Equal("Workshop sections", tabs.Find("nav.section-tabs").GetAttribute("aria-label"));
        Assert.Equal(4, tabs.FindAll("a.nav-link").Count);
        AngleSharp.Dom.IElement active = Assert.Single(tabs.FindAll("a.nav-link.active"));
        Assert.Equal("Workflows", active.TextContent.Trim());
        Assert.Equal("true", active.GetAttribute("aria-current"));
    }

    [Fact]
    public void SectionTabs_OnATabsOwnPage_MarksItAriaCurrentPage()
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo("settings");

        IRenderedComponent<SectionTabs> tabs = _context.Render<SectionTabs>(
            parameters => parameters.Add(p => p.Sections, NavigationCatalog.GetSections("Owner")));

        Assert.Equal("page", tabs.Find("a.nav-link.active").GetAttribute("aria-current"));
        Assert.Equal("Business Preferences", tabs.Find("a.nav-link.active").TextContent.Trim());
    }

    [Theory]
    [InlineData("expenses")]
    [InlineData("events")]
    [InlineData("order-planning")]
    public void SectionTabs_SingleLinkSections_ShowNoTabStrip(string route)
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo(route);

        IRenderedComponent<SectionTabs> tabs = _context.Render<SectionTabs>(
            parameters => parameters.Add(p => p.Sections, NavigationCatalog.GetSections("Owner")));

        Assert.Empty(tabs.FindAll("nav.section-tabs"));
    }

    [Fact]
    public void SectionTabs_Staff_DoNotListOwnerTabs()
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo("workshop");

        IRenderedComponent<SectionTabs> tabs = _context.Render<SectionTabs>(
            parameters => parameters.Add(p => p.Sections, NavigationCatalog.GetSections("Staff")));

        Assert.Equal(["Production", "Workflows"], tabs.FindAll("a.nav-link").Select(a => a.TextContent.Trim()));
    }

    [Theory]
    [InlineData("/costing?variantId=0b6c1f9e-0000-0000-0000-000000000001", "workshop/recipes?variantId=0b6c1f9e-0000-0000-0000-000000000001")]
    [InlineData("/costing", "workshop/recipes")]
    public void OldCostingAddress_RedirectsToRecipesKeepingTheQuery(string from, string expected)
    {
        NavigationManager navigation = _context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(from);

        _context.Render<LegacyCosting>();

        Assert.EndsWith("/" + expected, navigation.Uri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/catalog/pieces")]
    [InlineData("/catalog/pieces/new?variantId=0b6c1f9e-0000-0000-0000-000000000001")]
    [InlineData("/catalog/pieces/0b6c1f9e-0000-0000-0000-000000000002")]
    public void OldPieceAddress_RedirectsToVariants(string from)
    {
        NavigationManager navigation = _context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(from);

        _context.Render<PiecesRedirect>();

        Assert.EndsWith("/catalog/variants", navigation.Uri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Lookup", "lookup")]
    [InlineData("Inventory", "stock")]
    [InlineData("Catalog", "catalog/products")]
    public void ProductsTabs_PointAtTheExistingPages(string label, string href) =>
        Assert.Equal(href, Section("Owner", "Products").Tabs.Single(tab => tab.Label == label).Href);
}
