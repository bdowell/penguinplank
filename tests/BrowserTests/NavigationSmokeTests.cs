using System.Text.RegularExpressions;
using BrowserTests.Hosting;
using Microsoft.Playwright;
namespace BrowserTests;

/// <summary>
/// The consolidated sidebar in Chromium: direct links, refresh, Back and Forward, active states, the old Costing address and
/// who can open Expenses.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class NavigationSmokeTests
{
    private const string StaffPassword = "Staff!Browser#2025";
    private readonly BrowserWorkflowFixture _fixture;

    public NavigationSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Owner_SidebarListsEightEntriesAndFollowsRoutesBackForwardAndRefreshAsync()
    {
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        ILocator sidebar = page.GetByRole(AriaRole.Navigation, new PageGetByRoleOptions { Name = "Primary" });

        await Assertions.Expect(sidebar.GetByRole(AriaRole.Link)).ToHaveTextAsync(
            ["Dashboard", "Orders", "Order Planning", "Products", "Workshop", "Events", "Sales", "Marketing", "Expenses", "Settings"]);

        // Products has one row of tabs: Products, Variants and Inventory, with no second strip inside the page.
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/variants");
        await Assertions.Expect(page.Locator("nav.section-tabs a")).ToHaveTextAsync(["Products", "Variants", "Inventory"]);
        await Assertions.Expect(page.Locator("nav.section-tabs a.active")).ToHaveTextAsync("Variants");
        await Assertions.Expect(page.Locator(".nav-tabs")).ToHaveCountAsync(1);

        // A tab of a section highlights the section, and the tab itself is the current page.
        await page.GotoAsync($"{_fixture.BaseUrl}/stock");
        await Assertions.Expect(sidebar.Locator("a.active")).ToHaveTextAsync("Products");
        await Assertions.Expect(page.Locator("nav.section-tabs a.active")).ToHaveTextAsync("Inventory");
        await Assertions.Expect(page.Locator("nav.section-tabs a[aria-current=page]")).ToHaveTextAsync("Inventory");

        // Moving by the sidebar, then Back and Forward, keeps the highlight in step with the URL.
        await sidebar.GetByRole(AriaRole.Link, new LocatorGetByRoleOptions { Name = "Expenses" }).ClickAsync();
        await page.WaitForURLAsync(new Regex("/expenses$"));
        await Assertions.Expect(sidebar.Locator("a.active")).ToHaveTextAsync("Expenses");
        await page.GoBackAsync();
        await page.WaitForURLAsync(new Regex("/stock$"));
        await Assertions.Expect(sidebar.Locator("a.active")).ToHaveTextAsync("Products");
        await page.GoForwardAsync();
        await page.WaitForURLAsync(new Regex("/expenses$"));
        await Assertions.Expect(sidebar.Locator("a.active")).ToHaveTextAsync("Expenses");

        // A refresh on a deep link stays on that page with the same highlight.
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop/workflows");
        await page.ReloadAsync();
        await Assertions.Expect(sidebar.Locator("a.active")).ToHaveTextAsync("Workshop");
        await Assertions.Expect(page.Locator("nav.section-tabs a.active")).ToHaveTextAsync("Workflows");
    }

    [Fact]
    public async Task OldCostingAddress_RedirectsToWorkshopRecipesKeepingTheQueryAsync()
    {
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        Guid variantId = Guid.NewGuid();

        await page.GotoAsync($"{_fixture.BaseUrl}/costing?variantId={variantId}");

        await page.WaitForURLAsync(new Regex($"/workshop/recipes\\?variantId={variantId}$"));
        await Assertions.Expect(page.Locator("nav.section-tabs a.active")).ToHaveTextAsync("Recipes");
        // The redirect replaces the history entry, so Back does not bounce the user forward again.
        await page.GotoAsync($"{_fixture.BaseUrl}/stock");
        await page.GoBackAsync();
        await page.WaitForURLAsync(new Regex("/workshop/recipes"));
    }

    [Fact]
    public async Task Owner_CatalogPageOffersImportCatalogWhichOpensTheImportWorkflowAsync()
    {
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/products");
        await page.Locator("#import-catalog").ClickAsync();

        await page.WaitForURLAsync(new Regex("/catalog/import$"));
        await Assertions.Expect(page.GetByRole(AriaRole.Navigation, new PageGetByRoleOptions { Name = "Primary" }).Locator("a.active"))
            .ToHaveTextAsync("Products");
    }

    [Fact]
    public async Task Staff_DoNotSeeOwnerEntriesAndCannotOpenExpensesAsync()
    {
        string email = $"s{Guid.NewGuid().ToString("N")[..6]}@pp.test";
        await _fixture.Seed.CreateStaffAsync(email, StaffPassword);
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, email, StaffPassword);
        ILocator sidebar = page.GetByRole(AriaRole.Navigation, new PageGetByRoleOptions { Name = "Primary" });

        await Assertions.Expect(sidebar.GetByRole(AriaRole.Link)).ToHaveTextAsync(["Dashboard", "Products", "Workshop", "Events", "Sales"]);
        await page.GotoAsync($"{_fixture.BaseUrl}/expenses");
        await Assertions.Expect(page.GetByText("Only the owner can open this area.")).ToBeVisibleAsync();
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/products");
        await Assertions.Expect(page.Locator("#import-catalog")).ToHaveCountAsync(0);
    }
}
