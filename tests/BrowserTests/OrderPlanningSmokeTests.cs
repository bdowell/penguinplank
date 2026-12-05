using BrowserTests.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;
namespace BrowserTests;

/// <summary>
/// Order planning in Chromium against the real API and SQL Server: the pull/make split, the review states, keyboard use and a
/// narrow viewport. Faire orders and Shopify-synced stock are seeded in the database, because the real import needs a PDF and the
/// real sync needs Shopify.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class OrderPlanningSmokeTests
{
    private const int NarrowViewportWidth = 360;
    private const int NarrowViewportHeight = 640;
    private readonly BrowserWorkflowFixture _fixture;

    public OrderPlanningSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task OrderPlanning_NarrowViewport_ShowsPullMakeAndReviewAndWorksByKeyboardAsync()
    {
        // Arrange
        string token = Guid.NewGuid().ToString("N")[..8];
        Guid productId = await _fixture.Seed.CreateProductAsync($"Planner product {token}");
        Guid variantId = await _fixture.Seed.CreateVariantAsync(productId, $"PLAN-{token}");
        string orderNumber = $"FA-{token}";
        await SeedOrderAsync(variantId, orderNumber);
        await using IBrowserContext context = await _fixture.NewContextAsync(NarrowViewportWidth, NarrowViewportHeight);
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act: open Order Planning from the sidebar with the keyboard.
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop/recipes");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Toggle navigation menu" }).FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.Locator("#primary-navigation").GetByRole(AriaRole.Link, new LocatorGetByRoleOptions { Name = "Order Planning" }).FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForURLAsync(new System.Text.RegularExpressions.Regex("/order-planning$"));

        // Assert
        ILocator order = page.Locator(".order-selector li", new PageLocatorOptions { HasText = orderNumber });
        await Assertions.Expect(order).ToBeVisibleAsync();
        await order.Locator("input[type=checkbox]").CheckAsync();
        ILocator row = page.Locator($"#plan-row-{variantId:N}");
        await Assertions.Expect(row).ToBeVisibleAsync();
        await Assertions.Expect(row.Locator("td").Nth(0)).ToHaveTextAsync("3");
        await Assertions.Expect(row.Locator("td").Nth(1)).ToHaveTextAsync("1");
        await Assertions.Expect(row.Locator("td").Nth(2)).ToHaveTextAsync("2");
        await Assertions.Expect(page.Locator("#plan-status")).ToHaveTextAsync("Incomplete");
        await Assertions.Expect(page.Locator("#unmatched-lines")).ToContainTextAsync("Review match");

        // Keyboard: the To make filter is a native button reached by Tab and pressed with Enter.
        await page.Locator("#filter-make").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#filter-make")).ToHaveAttributeAsync("aria-pressed", "true");

        // Narrow viewport: the page itself must not scroll sideways.
        bool overflows = await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > window.innerWidth + 1");
        Assert.False(overflows);
    }

    private async Task SeedOrderAsync(Guid variantId, string orderNumber)
    {
        // A plain context (no audit interceptor) writes the rows directly, the way the integration suite arranges data.
        DbContextOptions<PenguinPlankDbContext> options = new DbContextOptionsBuilder<PenguinPlankDbContext>().UseSqlServer(_fixture.Api.ConnectionString).Options;
        await using PenguinPlankDbContext context = new(options);
        Guid connectionId = Guid.NewGuid();
        Guid locationId = Guid.NewGuid();
        Guid orderId = Guid.NewGuid();
        context.IntegrationConnections.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = $"{Guid.NewGuid():N}.example", ApiVersion = "2025-01" });
        context.Locations.Add(new PenguinPlank.Domain.Inventory.Location { Id = locationId, LocationCode = $"SHOPIFY-{Guid.NewGuid():N}", Name = "Shopify warehouse", Type = LocationType.Shopify });
        context.ShopifyVariantLinks.Add(new ShopifyVariantLink
        {
            Id = Guid.NewGuid(),
            ConnectionId = connectionId,
            VariantId = variantId,
            ShopifyVariantId = $"gid://shopify/ProductVariant/{variantId:N}",
            ShopifyInventoryItemId = $"gid://shopify/InventoryItem/{variantId:N}",
        });
        context.InventoryBalances.Add(new InventoryBalance { Id = Guid.NewGuid(), VariantId = variantId, LocationId = locationId, Quantity = 1 });
        context.FaireOrders.Add(new FaireOrder { Id = orderId, OrderNumber = orderNumber, OrderDate = new DateOnly(2026, 12, 1), ShipDate = new DateOnly(2026, 12, 12) });
        context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 1, Sku = "X", Description = "Matched board", Quantity = 3, UnitPrice = 10, VariantId = variantId });
        context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 2, Sku = null, Description = "Unmatched board", Quantity = 2, UnitPrice = 10 });
        await context.SaveChangesAsync();
    }
}
