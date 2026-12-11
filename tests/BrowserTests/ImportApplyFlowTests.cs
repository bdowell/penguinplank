using System.Text.RegularExpressions;
using BrowserTests.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;

namespace BrowserTests;

/// <summary>
/// Requirement 19.6 in the real Blazor client: an Owner uploads the committed sample Shopify export, reviews the
/// preview, confirms the apply, and finds the created Draft products in the catalog list; and an Owner creates a
/// product and a variant through their Create_Forms. The piece Create_Form is not part of this file: it has no route
/// (the page is dormant because stock is counted per variant), so no browser can open it.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class ImportApplyFlowTests
{
    private const string CostSentinel = "COST-SENTINEL-7731.19";

    private readonly BrowserWorkflowFixture _fixture;

    public ImportApplyFlowTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Owner_UploadsExportReviewsAppliesAndFindsDraftProductsInTheCatalogListAsync()
    {
        string account = $"shop-{Guid.NewGuid():N}"[..20] + ".myshopify.com";
        await SeedConnectionAsync(account);
        await using IBrowserContext browser = await _fixture.NewContextAsync();
        IPage page = await browser.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Upload and review.
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/import");
        await page.Locator("#import-connection").SelectOptionAsync(new SelectOptionValue { Label = account });
        await page.Locator("#import-unit").FillAsync("each");
        await page.Locator("#import-file").SetInputFilesAsync(FindFixture());
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Upload and preview" }).ClickAsync();
        ILocator apply = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Review and apply" });
        await Assertions.Expect(apply).ToBeEnabledAsync(new LocatorAssertionsToBeEnabledOptions { Timeout = 30_000 });
        await Assertions.Expect(page.GetByText("Rows in the file")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText(CostSentinel)).ToHaveCountAsync(0);

        // Confirm and apply.
        await apply.ClickAsync();
        ILocator dialog = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(dialog).ToContainTextAsync("Nothing is published");
        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Apply import" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = "Import complete" }))
            .ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = 30_000 });
        await Assertions.Expect(page.GetByText("New products and variants are in Draft")).ToBeVisibleAsync();

        // Open the product list and find the created products as Draft.
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "View products" }).ClickAsync();
        await page.WaitForURLAsync(new Regex("/catalog/products$"));
        await page.Locator("#product-search").FillAsync("Maple Cheese Board");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Search" }).ClickAsync();
        ILocator row = page.Locator("table[aria-label='Products'] tbody tr").Filter(new LocatorFilterOptions { HasText = "Maple Cheese Board" });
        await Assertions.Expect(row).ToHaveCountAsync(1);
        // One Status column: a Draft badge, and no Archived badge for an active product.
        await Assertions.Expect(row.Locator("td[data-label='Status']")).ToHaveTextAsync("Draft");

        // The archived product of the export was not imported.
        await page.Locator("#product-search").FillAsync("Oak Serving Tray");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Search" }).ClickAsync();
        await Assertions.Expect(page.GetByText("No products found.")).ToBeVisibleAsync();

        // The server holds the imported products as Draft.
        await using PenguinPlankDbContext context = CreateContext();
        List<Product> imported = await context.Products
            .Where(product => product.Name == "Maple Cheese Board" || product.Name == "Walnut Board" || product.Name == "Hickory Charcuterie Board")
            .ToListAsync();
        Assert.Equal(4, imported.Count);
        Assert.All(imported, product => Assert.Equal(PublicationState.Draft, product.PublicationState));
        Assert.Equal(0, await context.ProductVariants.CountAsync(variant => variant.Barcode != null && variant.Barcode.Contains(CostSentinel)));
    }

    [Fact]
    public async Task Owner_CreatesAProductAndAVariantThroughTheirFormsAsync()
    {
        string name = $"Browser board {Guid.NewGuid():N}"[..28];
        string sku = $"BRW-{Guid.NewGuid():N}"[..16];
        await using IBrowserContext browser = await _fixture.NewContextAsync();
        IPage page = await browser.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Product form.
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/products/new");
        await Assertions.Expect(page.Locator("#product-create-draft-note")).ToContainTextAsync("Draft");
        await page.Locator("#product-name").FillAsync(name);
        await page.Locator("#product-category").FillAsync("Cutting Board");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Create product" }).ClickAsync();
        await page.WaitForURLAsync(new Regex("/catalog/products/[0-9a-fA-F-]{36}$"));
        Guid productId = Guid.Parse(page.Url[(page.Url.LastIndexOf('/') + 1)..]);

        // Variant form, opened from the product page.
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Add variant" }).ClickAsync();
        await Assertions.Expect(page.Locator("#variant-product")).ToHaveValueAsync(productId.ToString());
        await page.Locator("#variant-sku").FillAsync(sku);
        await page.Locator("#variant-unit").FillAsync("each");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Create variant" }).ClickAsync();
        await page.WaitForURLAsync(new Regex("/catalog/variants/[0-9a-fA-F-]{36}$"));
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = sku })).ToBeVisibleAsync();

        // Both records are stored as Draft and the product appears in the list.
        await using PenguinPlankDbContext context = CreateContext();
        Product product = await context.Products.SingleAsync(row => row.Id == productId);
        Assert.Equal(name, product.Name);
        Assert.Equal(PublicationState.Draft, product.PublicationState);
        Assert.Equal(sku, (await context.ProductVariants.SingleAsync(row => row.ProductId == productId)).Sku);
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/products");
        await page.Locator("#product-search").FillAsync(name);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Search" }).ClickAsync();
        await Assertions.Expect(page.Locator($"#product-{productId} a.product-link")).ToHaveTextAsync(name);
    }

    private PenguinPlankDbContext CreateContext()
    {
        DbContextOptions<PenguinPlankDbContext> options = new DbContextOptionsBuilder<PenguinPlankDbContext>()
            .UseSqlServer(_fixture.Api.ConnectionString)
            .Options;
        return new PenguinPlankDbContext(options);
    }

    private async Task SeedConnectionAsync(string account)
    {
        await using PenguinPlankDbContext context = CreateContext();
        context.IntegrationConnections.Add(new IntegrationConnection
        {
            Id = Guid.NewGuid(),
            Platform = "Shopify",
            Account = account,
            Scopes = "read",
            ApiVersion = "v1",
            EnabledCapabilities = "orders",
            CredentialReference = "vault://test/secret",
        });
        await context.SaveChangesAsync();
    }

    private static string FindFixture()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "tests", "Fixtures", "CatalogImport", "shopify-products-synthetic.csv");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("The synthetic Shopify export fixture was not found.");
    }
}
