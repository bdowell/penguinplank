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
        Assert.Equal(["Products", "Variants", "Inventory"], Section("Owner", "Products").Tabs.Select(tab => tab.Label));
        Assert.Equal(["Production", "Workflows", "Wood Types", "Recipes"], Section("Owner", "Workshop").Tabs.Select(tab => tab.Label));
        Assert.Equal(["Sales", "Wholesale"], Section("Owner", "Sales").Tabs.Select(tab => tab.Label));
        Assert.Equal(["Business Preferences", "Integrations"], Section("Owner", "Settings").Tabs.Select(tab => tab.Label));
        Assert.Empty(Section("Owner", "Events").Tabs);
        Assert.Empty(Section("Owner", "Expenses").Tabs);
    }

    [Fact]
    public void GetSections_Owner_ListsMarketingAfterSalesWithTheContentPlannerTab()
    {
        string[] labels = [.. NavigationCatalog.GetSections("Owner").Select(section => section.Label)];
        NavigationSection marketing = Section("Owner", "Marketing");

        Assert.Equal(Array.IndexOf(labels, "Sales") + 1, Array.IndexOf(labels, "Marketing"));
        Assert.Equal("marketing/content-planner", marketing.Href);
        Assert.Equal(["Content Planner"], marketing.Tabs.Select(tab => tab.Label));
        Assert.Equal("marketing/content-planner", marketing.Tabs.Single().Href);
    }

    [Fact]
    public void GetSections_Staff_DoesNotListMarketing() =>
        Assert.DoesNotContain(NavigationCatalog.GetSections("Staff"), section => section.Label == "Marketing");

    [Theory]
    [InlineData("marketing/content-planner")]
    [InlineData("marketing/content-planner/new?sourceType=Event&sourceId=0b6c1f9e-0000-0000-0000-000000000000")]
    [InlineData("marketing/content-planner/0b6c1f9e-0000-0000-0000-000000000000")]
    public void FindTab_ContentPlannerRoutes_StayOnTheContentPlannerTab(string route)
    {
        NavigationSection? section = NavigationCatalog.FindSection(NavigationCatalog.GetSections("Owner"), route);

        Assert.Equal("Marketing", section?.Label);
        Assert.Equal("Content Planner", NavigationCatalog.FindTab(section!, route)?.Label);
    }

    [Fact]
    public void FindSection_ContentPlannerRoute_IsNotFoundForStaffBecauseTheSectionIsHidden() =>
        Assert.Null(NavigationCatalog.FindSection(NavigationCatalog.GetSections("Staff"), "marketing/content-planner"));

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
    [InlineData("workshop", "Workshop")]
    [InlineData("workshop/workflows/new", "Workshop")]
    [InlineData("workshop/recipes?variantId=abc", "Workshop")]
    [InlineData("workshop/wood-types", "Workshop")]
    [InlineData("events/0b6c1f9e-0000-0000-0000-000000000000/packing", "Events")]
    [InlineData("markets", "Events")]
    [InlineData("sales", "Sales")]
    [InlineData("wholesale", "Sales")]
    [InlineData("marketing", "Marketing")]
    [InlineData("marketing/content-planner/new", "Marketing")]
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
    [InlineData("Owner")]
    [InlineData("Staff")]
    public void GetSections_AnyRole_ProductsTabsAreProductsVariantsInventoryInOrder(string role) =>
        Assert.Equal(["Products", "Variants", "Inventory"], Section(role, "Products").Tabs.Select(tab => tab.Label));

    [Theory]
    [InlineData("lookup")]
    [InlineData("photos-listings")]
    public void FindSection_RemovedProductsRoute_MatchesNothing(string route) =>
        Assert.Null(NavigationCatalog.FindSection(NavigationCatalog.GetSections("Owner"), route));

    [Theory]
    [InlineData("/lookup")]
    [InlineData("/photos-listings")]
    public void RemovedPages_NoComponentAnswersTheirRoute(string route)
    {
        string[] templates = [.. typeof(NavigationCatalog).Assembly.GetTypes().SelectMany(Routes)];

        Assert.DoesNotContain(route, templates, StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("catalog/products", "Products")]
    [InlineData("catalog/products/new", "Products")]
    [InlineData("catalog/products/0b6c1f9e-0000-0000-0000-000000000000", "Products")]
    [InlineData("catalog/import", "Products")]
    [InlineData("catalog/pieces", "Products")]
    [InlineData("catalog/pieces/new?variantId=0b6c1f9e-0000-0000-0000-000000000001", "Products")]
    [InlineData("catalog/pieces/0b6c1f9e-0000-0000-0000-000000000002", "Products")]
    [InlineData("catalog/variants", "Variants")]
    [InlineData("catalog/variants/new", "Variants")]
    [InlineData("catalog/variants/new?productId=0b6c1f9e-0000-0000-0000-000000000001", "Variants")]
    [InlineData("/catalog/variants/0b6c1f9e-0000-0000-0000-000000000000", "Variants")]
    [InlineData("stock", "Inventory")]
    public void FindTab_ProductsRoutes_StayOnTheirTab(string route, string expected) =>
        Assert.Equal(expected, NavigationCatalog.FindTab(Section("Owner", "Products"), route)?.Label);

    [Fact]
    public void SectionTabs_OnAVariantDetailPage_ShowsProductsTabsWithVariantsCurrent()
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo("catalog/variants/0b6c1f9e-0000-0000-0000-000000000000");

        IRenderedComponent<SectionTabs> tabs = _context.Render<SectionTabs>(
            parameters => parameters.Add(p => p.Sections, NavigationCatalog.GetSections("Staff")));

        Assert.Equal(["Products", "Variants", "Inventory"], tabs.FindAll("a.nav-link").Select(a => a.TextContent.Trim()));
        AngleSharp.Dom.IElement active = Assert.Single(tabs.FindAll("a.nav-link.active"));
        Assert.Equal("Variants", active.TextContent.Trim());
        Assert.Equal("true", active.GetAttribute("aria-current"));
    }

    [Fact]
    public void NavMenu_Owner_RendersTheNineLinksAndMarksTheCurrentPage()
    {
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo("workshop/recipes?variantId=x");

        IRenderedComponent<NavMenu> menu = _context.Render<NavMenu>(
            parameters => parameters.Add(p => p.Sections, NavigationCatalog.GetSections("Owner")));

        string[] links = [.. menu.FindAll("nav a.nav-link").Select(a => a.TextContent.Trim())];
        Assert.Equal(["Dashboard", "Orders", "Order Planning", "Products", "Workshop", "Events", "Sales", "Marketing", "Expenses", "Settings"], links);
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
    [InlineData("Products", "catalog/products")]
    [InlineData("Variants", "catalog/variants")]
    [InlineData("Inventory", "stock")]
    public void ProductsTabs_PointAtTheExistingPages(string label, string href) =>
        Assert.Equal(href, Section("Owner", "Products").Tabs.Single(tab => tab.Label == label).Href);
}
