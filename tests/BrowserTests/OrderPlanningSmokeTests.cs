using System.Globalization;
using BrowserTests.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace BrowserTests;

/// <summary>
/// Order planning in Chromium against the real API and SQL Server: three open Faire orders plan together, stock is shared by
/// ship date, a single order shows its share, the lumber shopping list recalculates and copies, printing shows only the
/// shopping list, the Faire packing-slip import still works, and a narrow screen does not scroll sideways. Shopify-synced
/// stock and recipes are seeded in the database, because the real sync needs Shopify.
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
    public async Task OrderPlanning_ThreeOpenOrders_CombinedPlanSingleOrderAndShoppingListAsync()
    {
        // Arrange: board A has 4 available in Shopify, board B none; three orders need 3 A, 3 A and 2 B.
        string token = Guid.NewGuid().ToString("N")[..8];
        Guid productId = await _fixture.Seed.CreateProductAsync($"Planner board {token}");
        Guid boardA = await _fixture.Seed.CreateVariantAsync(productId, $"PLAN-A-{token}");
        Guid boardB = await _fixture.Seed.CreateVariantAsync(productId, $"PLAN-B-{token}");
        string cherry = $"Cherry {token} (4/4)";
        string walnut = $"Walnut {token} (4/4 FAS)";
        Guid[] orders = await SeedAsync(token, [(boardA, 4, cherry, 6.99m), (boardB, 0, walnut, 11.16m)],
        [
            ($"FA1-{token}", new DateOnly(2026, 12, 10), boardA, 3),
            ($"FA2-{token}", new DateOnly(2026, 12, 12), boardA, 3),
            ($"FA3-{token}", new DateOnly(2026, 12, 14), boardB, 2),
        ]);
        await using IBrowserContext context = await _fixture.NewContextAsync();
        await context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"], new BrowserContextGrantPermissionsOptions { Origin = _fixture.BaseUrl });
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act + Assert: the combined plan of every open order.
        await page.GotoAsync($"{_fixture.BaseUrl}/order-planning");
        await Assertions.Expect(page.Locator($"#plan-row-{boardA:N}")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#summary-pull")).ToHaveTextAsync("4 units");
        await Assertions.Expect(page.Locator("#summary-make")).ToHaveTextAsync("4 units");
        await Assertions.Expect(page.Locator("#lumber-heading")).ToBeHiddenAsync();
        await page.Locator("#lumber-toggle").ClickAsync();
        await Assertions.Expect(page.Locator("#lumber-table tbody tr")).ToHaveCountAsync(2);

        // On hand is unknown until entered; Assume zero on hand buys the whole requirement: 2 bd ft of each wood.
        await Assertions.Expect(page.Locator("#lumber-partial")).ToBeVisibleAsync();
        await page.Locator("#lumber-assume-zero").ClickAsync();
        await Assertions.Expect(page.Locator("#lumber-total")).ToHaveTextAsync("$36.30");
        string walnutKey = Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(walnut)).ToLowerInvariant();
        await page.Locator($"#buy-{walnutKey}").FillAsync("4");
        await page.Locator($"#buy-{walnutKey}").PressAsync("Tab");
        await Assertions.Expect(page.Locator("#lumber-total")).ToHaveTextAsync("$58.62");
        await Assertions.Expect(page.Locator("#summary-lumber")).ToHaveTextAsync("$58.62");

        await page.Locator("#lumber-copy").ClickAsync();
        await Assertions.Expect(page.Locator("#lumber-copy-status")).ToHaveTextAsync("Shopping list copied.");
        string copied = await page.EvaluateAsync<string>("() => navigator.clipboard.readText()");
        Assert.Contains("All open orders (3)", copied, StringComparison.Ordinal);
        Assert.Contains($"{walnut}: buy 4.0 bd ft", copied, StringComparison.Ordinal);
        Assert.Contains("Estimated total: $58.62", copied, StringComparison.Ordinal);

        // Printing shows the shopping list and hides the rest of the page.
        await page.EmulateMediaAsync(new PageEmulateMediaOptions { Media = Media.Print });
        Assert.True(await page.Locator("#lumber-heading").IsVisibleAsync());
        Assert.False(await page.Locator("#fulfillment-table").EvaluateAsync<bool>("element => getComputedStyle(element).visibility === 'visible'"));
        Assert.False(await page.Locator("#lumber-assume-zero").IsVisibleAsync());
        await page.EmulateMediaAsync(new PageEmulateMediaOptions { Media = Media.Screen });

        // The later order alone shows its share of the full plan: 1 to pull and 2 to make.
        await page.Locator($"#open-faire{orders[1]:N}").ClickAsync();
        await page.WaitForURLAsync(new System.Text.RegularExpressions.Regex($"/order-planning/faire/{orders[1]:D}$"));
        await Assertions.Expect(page.Locator("#summary-pull")).ToHaveTextAsync("1 unit");
        await Assertions.Expect(page.Locator("#summary-make")).ToHaveTextAsync("2 units");
        await Assertions.Expect(page.Locator("#lumber-scope")).ToContainTextAsync($"FA2-{token}");
    }

    [Fact]
    public async Task OrderPlanning_FaireImportAndNarrowViewport_StillWorkAsync()
    {
        string number = $"SLIP{Guid.NewGuid().ToString("N")[..8]}".ToUpperInvariant();
        await using IBrowserContext context = await _fixture.NewContextAsync(NarrowViewportWidth, NarrowViewportHeight);
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act: open Order Planning from the sidebar with the keyboard, then import a packing slip.
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop/recipes");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Toggle navigation menu" }).FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.Locator("#primary-navigation").GetByRole(AriaRole.Link, new LocatorGetByRoleOptions { Name = "Order Planning" }).FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForURLAsync(new System.Text.RegularExpressions.Regex("/order-planning$"));
        await page.Locator("#import-faire-toggle").ClickAsync();
        await page.Locator("#faire-upload").SetInputFilesAsync(new FilePayload { Name = "slip.pdf", MimeType = "application/pdf", Buffer = Slip(number) });

        // Assert: the imported order is open and its unmatched lines are listed for matching.
        await Assertions.Expect(page.Locator("#plan-orders")).ToContainTextAsync(number);
        await Assertions.Expect(page.Locator("#unmatched-lines")).ToContainTextAsync("bread board");
        bool overflows = await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > window.innerWidth + 1");
        Assert.False(overflows);
    }

    // Seeds a Shopify connection linked to the workshop, each variant's Shopify count, recipe and wood price, and the orders.
    private async Task<Guid[]> SeedAsync(string token, (Guid Variant, int Available, string Wood, decimal Price)[] variants, (string Number, DateOnly Ship, Guid Variant, int Quantity)[] orders)
    {
        DbContextOptions<PenguinPlankDbContext> options = new DbContextOptionsBuilder<PenguinPlankDbContext>().UseSqlServer(_fixture.Api.ConnectionString).Options;
        await using PenguinPlankDbContext context = new(options);

        // Browser tests share one database, so orders other tests left open are closed to keep this plan to its own three.
        await context.FaireOrders.Where(order => order.ShippedAtUtc == null).ExecuteUpdateAsync(setters => setters.SetProperty(order => order.ShippedAtUtc, DateTimeOffset.UtcNow));
        Guid connectionId = Guid.NewGuid();
        string account = $"{connectionId:N}.example";
        string location = $"gid://shopify/Location/{token}";
        context.IntegrationConnections.Add(new IntegrationConnection { Id = connectionId, Platform = "Shopify", Account = account, ApiVersion = "2025-01" });
        context.EntityMappings.Add(new EntityMapping { Id = Guid.NewGuid(), ConnectionId = connectionId, Platform = "Shopify", Account = account, ExternalId = location, OwnerType = "Location", InternalId = PhaseBReferenceData.WorkshopLocationId });
        foreach ((Guid variant, int available, string wood, decimal price) in variants)
        {
            string item = $"gid://shopify/InventoryItem/{variant:N}";
            context.ShopifyVariantLinks.Add(new ShopifyVariantLink { Id = Guid.NewGuid(), ConnectionId = connectionId, VariantId = variant, ShopifyVariantId = $"gid://shopify/ProductVariant/{variant:N}", ShopifyInventoryItemId = item });
            context.ShopifyInventorySnapshots.Add(new ShopifyInventorySnapshot { Id = Guid.NewGuid(), ConnectionId = connectionId, ShopifyInventoryItemId = item, ShopifyLocationId = location, LocationName = "Workshop", Available = available, SyncedAtUtc = DateTimeOffset.UtcNow });
            Guid species = Guid.NewGuid();
            Guid recipe = Guid.NewGuid();
            Guid part = Guid.NewGuid();
            context.WoodSpecies.Add(new WoodSpecies { Id = species, Name = wood, PricePerBoardFoot = price });
            context.LumberRecipes.Add(new LumberRecipe { Id = recipe, VariantId = variant });

            // 12 x 8 x 1 inch with 50% waste: one board foot per board.
            context.LumberRecipeParts.Add(new LumberRecipePart { Id = part, LumberRecipeId = recipe, Name = "Top", Quantity = 1, Grain = LumberGrain.Edge, LengthInches = 12, WidthInches = 8, ThicknessInches = 1, WastePercent = 50 });
            context.LumberRecipeStrips.Add(new LumberRecipeStrip { Id = Guid.NewGuid(), LumberRecipePartId = part, WoodSpeciesId = species, Count = 2, WidthInches = 4, PricePerBoardFoot = price });
        }

        List<Guid> ids = [];
        foreach ((string number, DateOnly ship, Guid variant, int quantity) in orders)
        {
            Guid orderId = Guid.NewGuid();
            ids.Add(orderId);
            context.FaireOrders.Add(new FaireOrder { Id = orderId, OrderNumber = number, OrderDate = new DateOnly(2026, 12, 1), ShipDate = ship });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = orderId, Position = 0, Sku = null, Description = "Board", Quantity = quantity, UnitPrice = 10, VariantId = variant });
        }

        await context.SaveChangesAsync();
        return [.. ids];
    }

    private static byte[] Slip(string number)
    {
        var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        var page = pdf.AddPage(612, 792);
        void Text(string text, double x, double y) => page.AddText(text, 10, new PdfPoint(x, y), font);

        Text("PACKING SLIP", 80, 740);
        Text("Order #", 80, 700);
        Text(number, 80, 680);
        Text("Order Date", 80, 660);
        Text("Dec 2, 2026", 80, 640);
        Text("Ship Date", 80, 620);
        Text("Dec 10, 2026", 80, 600);
        Text("SKU", 80, 550);
        Text("Item", 150, 550);
        Text("Qty.", 350, 550);
        Text("WSP", 380, 550);
        Text("Subtotal", 500, 550);
        Text("NOPE-1", 80, 520);
        Text("Walnut bread board", 150, 520);
        Text("2", 355, 520);
        Text("$10.50", 380, 520);
        Text("$21.00", 500, 520);
        Text("Item Subtotals", 80, 480);
        Text(2.ToString(CultureInfo.InvariantCulture), 355, 480);
        return pdf.Build();
    }
}
