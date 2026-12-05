using Bunit;
using PenguinPlank.Web.Layout;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Phase B navigation (requirements 16.1, 16.9): every Phase B area is visible to Staff and Owner, and
/// the shell links to it. Owner-only operations are controls inside those areas, not navigation entries.
/// </summary>
public sealed class PhaseBNavigationTests : IDisposable
{
    private static readonly string[] s_phaseBLabels = ["Stock", "Workshop", "Events", "Sales", "Lookup"];

    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Theory]
    [InlineData("Staff")]
    [InlineData("Owner")]
    public void GetItems_AnyActiveRole_IncludesEveryPhaseBAndDashboardEntry(string role)
    {
        string[] labels = [.. NavigationCatalog.GetItems(role).Select(i => i.Label)];

        Assert.Contains("Dashboard", labels);
        Assert.Contains("Products & Stock", labels);
        Assert.All(s_phaseBLabels, label => Assert.Contains(label, labels));
    }

    [Fact]
    public void GetItems_AnyRole_HasNoSeparateMarketsEntryBecauseEventsCoversMarkets()
    {
        string[] labels = [.. NavigationCatalog.GetItems("Owner").Select(i => i.Label)];

        Assert.DoesNotContain("Markets", labels);
        Assert.Contains("Events", labels);
    }

    [Fact]
    public void EventList_StillAnswersTheOldMarketsAddress()
    {
        string[] routes = [.. typeof(PenguinPlank.Web.Pages.Markets.EventList)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .Select(route => route.Template)];

        Assert.Contains("/events", routes);
        Assert.Contains("/markets", routes);
    }

    [Fact]
    public void GetItems_PhaseBEntries_UseDistinctRoutes()
    {
        string[] routes = [.. NavigationCatalog.GetItems("Owner").Select(i => i.Href)];

        Assert.Equal(routes.Length, routes.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void GetItems_Staff_IncludesNoOwnerOnlyNavigationBeyondPhaseA()
    {
        string[] staff = [.. NavigationCatalog.GetItems("Staff").Select(i => i.Label)];
        string[] owner = [.. NavigationCatalog.GetItems("Owner").Select(i => i.Label)];

        Assert.Equal(["Import catalog", "Expenses", "Integrations", "Settings"], owner.Except(staff));
    }

    [Fact]
    public void NavMenu_StaffItems_RendersLinksForPhaseBAreasAndNoOwnerEntries()
    {
        IRenderedComponent<NavMenu> menu = _context.Render<NavMenu>(
            parameters => parameters.Add(p => p.Items, NavigationCatalog.GetItems("Staff")));

        string[] links = [.. menu.FindAll("nav a.nav-link").Select(a => a.TextContent.Trim())];
        Assert.All(s_phaseBLabels, label => Assert.Contains(label, links));
        Assert.DoesNotContain("Settings", links);
        Assert.DoesNotContain("Integrations", links);
        Assert.Equal("stock", menu.FindAll("nav a.nav-link").Single(a => a.TextContent.Trim() == "Stock").GetAttribute("href"));
    }
}
