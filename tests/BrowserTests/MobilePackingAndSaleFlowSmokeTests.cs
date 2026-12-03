using System.Globalization;
using System.Text.RegularExpressions;
using BrowserTests.Hosting;
using Microsoft.Playwright;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace BrowserTests;

/// <summary>
/// Master scenario 15 end to end: in a phone-sized viewport a Staff member opens an Event's packing
/// checklist, ticks items and packs stock, then looks an item up by SKU and records a sale, using
/// only accessible controls (requirement 18.10, task 16.10).
/// </summary>
/// <remarks>
/// The stock, Event, allocation, and packing plan are arranged through the API; every step of the
/// scenario itself is made through the browser UI, and the stock and sale outcome is read back from
/// the API afterwards. Controls are found by role or label only.
/// </remarks>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class MobilePackingAndSaleFlowSmokeTests
{
    private const int NarrowViewportWidth = 360;
    private const int NarrowViewportHeight = 640;
    private const string StaffPassword = "Staff!Browser#2025";
    private const int WorkshopStock = 5;
    private const int PackedQuantity = 2;
    private const decimal SalePrice = 49.99m;

    private readonly BrowserWorkflowFixture _fixture;

    public MobilePackingAndSaleFlowSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task PackingAndSale_NarrowViewportWithAccessibleControls_ChecksPacksAndSellsAsync()
    {
        // Arrange: workshop stock, an Event with a reservation and a packing checklist, and a Staff account.
        SeedApiClient seed = _fixture.Seed;
        string eventName = Unique("Mobile market");
        string sku = Unique("SKU-MOBILE");
        string consumableName = Unique("Gift bags");
        Guid productId = await seed.CreateProductAsync(Unique("Mobile board"));
        Guid variantId = await seed.CreateVariantAsync(productId, sku);
        await seed.ReceiveWorkshopStockAsync(variantId, WorkshopStock);
        Guid eventId = await seed.CreateEventAsync(eventName);
        await seed.AllocateAsync(eventId, variantId, PackedQuantity);
        Guid templateId = await seed.CreatePackingTemplateAsync(Unique("Mobile kit"), variantId, PackedQuantity, consumableName);
        await seed.CreatePackingPlanAsync(eventId, templateId);
        Guid eventLocationId = (await seed.GetEventAsync(eventId)).LocationId
            ?? throw new InvalidOperationException("The Event has no Event Location.");
        EventPackingItemsResponse planned = await seed.GetPackingItemsAsync(eventId);
        string productLabel = Assert.Single(planned.Products).Label
            ?? throw new InvalidOperationException("The product line has no label.");
        string staffEmail = $"s{Guid.NewGuid().ToString("N")[..6]}@pp.test";
        await seed.CreateStaffAsync(staffEmail, StaffPassword);
        await using IBrowserContext context = await _fixture.NewContextAsync(NarrowViewportWidth, NarrowViewportHeight);
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, staffEmail, StaffPassword);

        // Act 1: open the packing checklist and tick the consumable and the product.
        await page.GotoAsync($"{_fixture.BaseUrl}/events/{eventId}/packing");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = $"Packing list: {eventName}" }))
            .ToBeVisibleAsync();
        await AssertNoHorizontalScrollAsync(page);
        ILocator consumableBox = page.GetByRole(AriaRole.Checkbox, new PageGetByRoleOptions { Name = $"Checked off {consumableName}" });
        ILocator productBox = page.GetByRole(AriaRole.Checkbox, new PageGetByRoleOptions { Name = $"Checked off {productLabel}" });
        await consumableBox.ClickAsync();
        await Assertions.Expect(consumableBox).ToBeCheckedAsync();
        await productBox.ClickAsync();
        await Assertions.Expect(productBox).ToBeCheckedAsync();

        // Act 2: pack the reserved quantity of the product to the Event Location.
        await page.GetByRole(
                AriaRole.Button,
                new PageGetByRoleOptions { Name = $"Pack and transfer {PackedQuantity} of {productLabel} to the event location" })
            .ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Article, new PageGetByRoleOptions { Name = productLabel }))
            .ToContainTextAsync(new Regex($@"Packed\s*{PackedQuantity}"));
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Pack and transfer" }))
            .ToHaveCountAsync(0);
        await AssertNoHorizontalScrollAsync(page);

        // Assert 1: the ticks are held by the server, and the packed stock moved to the Event Location.
        EventPackingItemsResponse confirmed = await seed.GetPackingItemsAsync(eventId);
        EventPackingItemResponse productLine = Assert.Single(confirmed.Products);
        Assert.True(productLine.IsChecked);
        Assert.Equal(PackedQuantity, productLine.ActualQuantity);
        Assert.True(Assert.Single(confirmed.Consumables).IsChecked);
        Assert.Equal(
            WorkshopStock - PackedQuantity,
            await seed.GetBalanceQuantityAsync(variantId, PhaseBReferenceData.WorkshopLocationId));
        Assert.Equal(PackedQuantity, await seed.GetBalanceQuantityAsync(variantId, eventLocationId));

        // Act 3: open Sales from the collapsed menu, look the item up by SKU, add it, and record the sale.
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Toggle navigation menu" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Sales", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Record a sale" }))
            .ToBeVisibleAsync();
        await page.GetByLabel("SKU, barcode, or piece code").FillAsync(sku);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Look up", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Add to sale" }).ClickAsync();
        await page.GetByLabel("Channel (required)").FillAsync("Market");
        await page.GetByLabel("Event id (optional)").FillAsync(eventId.ToString());
        await page.GetByLabel("Unit price in USD for line 1").FillAsync(SalePrice.ToString(CultureInfo.InvariantCulture));
        await AssertNoHorizontalScrollAsync(page);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Record sale", Exact = true }).ClickAsync();

        // Assert 2: the page confirms only after the server does, and the sale and balance are persisted.
        ILocator success = page.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Sale recorded." });
        await Assertions.Expect(success).ToBeVisibleAsync();
        await AssertNoHorizontalScrollAsync(page);
        string saleIdText = await success.GetByRole(AriaRole.Definition).First.InnerTextAsync();
        SaleResponse sale = await seed.GetSaleAsync(Guid.Parse(saleIdText.Trim()));
        Assert.Equal(eventId, sale.EventId);
        Assert.Equal(eventLocationId, sale.LocationId);
        SaleLineResponse line = Assert.Single(sale.Lines);
        Assert.Equal(variantId, line.VariantId);
        Assert.Equal(1, line.Quantity);
        Assert.Equal(SalePrice, line.UnitPrice);
        Assert.Equal(PackedQuantity - 1, await seed.GetBalanceQuantityAsync(variantId, eventLocationId));
    }

    private static async Task AssertNoHorizontalScrollAsync(IPage page)
    {
        bool fits = await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth");
        Assert.True(fits, "The page scrolls horizontally at a narrow width.");
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";
}
