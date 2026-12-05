using System.Text.RegularExpressions;
using BrowserTests.Hosting;
using Microsoft.Playwright;
using PenguinPlank.Contracts.Catalog;

namespace BrowserTests;

/// <summary>
/// Core-workflow smoke tests driving the real Blazor client in Chromium against the real API and
/// SQL Server (requirements A5 7.5: usable catalog workflows, including at narrow widths).
/// </summary>
/// <remarks>
/// Scenarios arrange products and variants through the API, perform the edit or variant create
/// through the browser UI, and assert the persisted result by reading the API afterwards.
/// </remarks>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class CoreWorkflowSmokeTests
{
    private const int NarrowViewportWidth = 360;
    private const int NarrowViewportHeight = 640;
    private const string StaffPassword = "Staff!Browser#2025";

    private readonly BrowserWorkflowFixture _fixture;

    public CoreWorkflowSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Login_ValidOwnerCredentials_ShowsSignedInShellAsync()
    {
        // Arrange
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();

        // Act
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Assert
        await Assertions.Expect(page.Locator(".signed-in-as"))
            .ToHaveTextAsync($"{BrowserApiFactory.OwnerEmail} (Owner)");
    }

    [Fact]
    public async Task Login_WrongPassword_ShowsErrorAndStaysSignedOutAsync()
    {
        // Arrange
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();

        // Act
        await page.GotoAsync($"{_fixture.BaseUrl}/login");
        await page.Locator("#login-email").FillAsync(BrowserApiFactory.OwnerEmail);
        await page.Locator("#login-password").FillAsync("Wrong!Password#1");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign in", Exact = true }).ClickAsync();

        // Assert
        await Assertions.Expect(page.Locator("#login-error")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign out" }))
            .ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Catalog_AnonymousVisitor_IsRedirectedToLoginAsync()
    {
        // Arrange
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();

        // Act
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/products");

        // Assert
        await page.WaitForURLAsync(new Regex(@"/login\?returnUrl="));
        await Assertions.Expect(page.Locator("#login-email")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task VariantEdit_OwnerChangesFinishAndPrice_PersistsAndShowsSavedAsync()
    {
        // Arrange: the variant is created through the API; the edit is made in the browser.
        SeedApiClient seed = _fixture.Seed;
        Guid productId = await seed.CreateProductAsync(Unique("Edit board"));
        Guid variantId = await seed.CreateVariantAsync(productId, Unique("SKU-EDIT"));

        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/variants/{variantId}");
        await Assertions.Expect(page.Locator("#variant-finish")).ToBeVisibleAsync();
        await page.Locator("#variant-finish").FillAsync("Satin walnut oil");
        await page.Locator("#variant-retail").FillAsync("59.50");
        await page.Locator("#variant-retail").PressAsync("Tab");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Save changes" }).ClickAsync();

        // Assert: the UI confirms, and the server holds the edited values.
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Saved." }))
            .ToBeVisibleAsync();

        VariantResponse persisted = await seed.GetVariantAsync(variantId);
        Assert.Equal("Satin walnut oil", persisted.Finish);
        Assert.Equal(59.50m, persisted.RetailPrice);
    }

    [Fact]
    public async Task VariantCreate_OwnerFillsRequiredFields_PersistsAndOpensNewVariantAsync()
    {
        // Arrange: only the product is seeded; the variant is created in the browser.
        SeedApiClient seed = _fixture.Seed;
        Guid productId = await seed.CreateProductAsync(Unique("Create board"));
        string sku = Unique("SKU-CREATE");

        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act: open the create page from the product's page, which preselects the product.
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/products/{productId}");
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Add variant" }).ClickAsync();
        await Assertions.Expect(page.Locator("#variant-product")).ToHaveValueAsync(productId.ToString());
        await page.Locator("#variant-sku").FillAsync(sku);
        await page.Locator("#variant-tracking").SelectOptionAsync("Quantity");
        await page.Locator("#variant-unit").FillAsync("each");
        await page.Locator("#variant-retail").FillAsync("42.50");
        await page.Locator("#variant-retail").PressAsync("Tab");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Create variant" }).ClickAsync();

        // Assert: the browser lands on the new variant's edit page, and the server holds the values.
        await page.WaitForURLAsync(new Regex("/catalog/variants/[0-9a-fA-F-]{36}$"));
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = sku }))
            .ToBeVisibleAsync();

        Guid variantId = Guid.Parse(page.Url[(page.Url.LastIndexOf('/') + 1)..]);
        VariantResponse persisted = await seed.GetVariantAsync(variantId);
        Assert.Equal(productId, persisted.ProductId);
        Assert.Equal(sku, persisted.Sku);
        Assert.Equal("Quantity", persisted.TrackingMode);
        Assert.Equal("each", persisted.UnitOfMeasure);
        Assert.Equal(42.50m, persisted.RetailPrice);
    }

    [Fact]
    public async Task VariantCreate_DuplicateSku_ShowsSkuErrorAndCreatesNothingAsync()
    {
        // Arrange: a variant already uses the SKU.
        SeedApiClient seed = _fixture.Seed;
        Guid productId = await seed.CreateProductAsync(Unique("Duplicate board"));
        string sku = Unique("SKU-DUP");
        await seed.CreateVariantAsync(productId, sku);

        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/variants/new?productId={productId}");
        await Assertions.Expect(page.Locator("#variant-product")).ToHaveValueAsync(productId.ToString());
        await page.Locator("#variant-sku").FillAsync(sku);
        await page.Locator("#variant-tracking").SelectOptionAsync("Quantity");
        await page.Locator("#variant-unit").FillAsync("each");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Create variant" }).ClickAsync();

        // Assert: the SKU field reports the conflict and the page stays on the create form.
        await Assertions.Expect(page.Locator("#variant-sku-error")).ToContainTextAsync("already used");
        await Assertions.Expect(page.Locator("#variant-sku")).ToHaveAttributeAsync("aria-invalid", "true");
        Assert.EndsWith("/catalog/variants/new?productId=" + productId, page.Url, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Logout_SignedInOwner_ReturnsToLoginAndBlocksCatalogAsync()
    {
        // Arrange
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Sign out" }).ClickAsync();

        // Assert: the sign-in form is shown, and a protected page now sends the visitor back to it.
        await page.WaitForURLAsync(new Regex("/login$"));
        await Assertions.Expect(page.Locator("#login-email")).ToBeVisibleAsync();

        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/products");
        await page.WaitForURLAsync(new Regex(@"/login\?returnUrl="));
        await Assertions.Expect(page.Locator("#login-email")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task ProductEdit_OwnerChangesNameAndCategory_PersistsAndShowsSavedAsync()
    {
        // Arrange
        SeedApiClient seed = _fixture.Seed;
        Guid productId = await seed.CreateProductAsync(Unique("Product edit"));
        string newName = Unique("Renamed product");

        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/products/{productId}");
        await Assertions.Expect(page.Locator("#product-name")).ToBeVisibleAsync();
        await page.Locator("#product-name").FillAsync(newName);
        await page.Locator("#product-category").FillAsync("Cutting boards");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Save changes" }).ClickAsync();

        // Assert
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Saved." }))
            .ToBeVisibleAsync();

        ProductResponse persisted = await seed.GetProductAsync(productId);
        Assert.Equal(newName, persisted.Name);
        Assert.Equal("Cutting boards", persisted.Category);
    }

    [Fact]
    public async Task PieceEdit_OwnerChangesFinishAndStatus_PersistsAndShowsSavedAsync()
    {
        // Arrange: a serialized variant with one piece, all created through the API.
        SeedApiClient seed = _fixture.Seed;
        Guid productId = await seed.CreateProductAsync(Unique("Piece board"));
        Guid variantId = await seed.CreateSerializedVariantAsync(productId, Unique("SKU-PIECE"));
        Guid pieceId = await seed.CreatePieceAsync(variantId, Unique("PC"));

        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/pieces/{pieceId}");
        await Assertions.Expect(page.Locator("#piece-finish")).ToBeVisibleAsync();
        await page.Locator("#piece-finish").FillAsync("Hand-rubbed oil");
        await page.Locator("#piece-status").FillAsync("Ready to list");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Save changes" }).ClickAsync();

        // Assert
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Saved." }))
            .ToBeVisibleAsync();

        PieceResponse persisted = await seed.GetPieceAsync(pieceId);
        Assert.Equal("Hand-rubbed oil", persisted.Finish);
        Assert.Equal("Ready to list", persisted.Status);
    }

    [Fact]
    public async Task CatalogFlow_NarrowViewport_ListsAndEditsWithoutHorizontalScrollAsync()
    {
        // Arrange
        SeedApiClient seed = _fixture.Seed;
        string productName = Unique("Narrow board");
        string sku = Unique("SKU-NARROW");
        Guid productId = await seed.CreateProductAsync(productName);
        Guid variantId = await seed.CreateVariantAsync(productId, sku);
        // A realistic-length address: the shell shows it in the top bar.
        string staffEmail = $"s{Guid.NewGuid().ToString("N")[..6]}@pp.test";
        await seed.CreateStaffAsync(staffEmail, StaffPassword);

        await using IBrowserContext context = await _fixture.NewContextAsync(NarrowViewportWidth, NarrowViewportHeight);
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, staffEmail, StaffPassword);

        // Act + Assert: the product table stacks into one readable column that fits the screen, and the
        // navigation menu is collapsed behind the toggle until it is opened.
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/products");
        await Assertions.Expect(page.GetByRole(AriaRole.Rowheader, new PageGetByRoleOptions { Name = productName }))
            .ToBeVisibleAsync();
        await AssertNoHorizontalScrollAsync(page);

        ILocator toggle = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Toggle navigation menu" });
        ILocator productsLink = page.Locator("#primary-navigation").GetByRole(AriaRole.Link, new LocatorGetByRoleOptions { Name = "Products", Exact = true });
        await Assertions.Expect(toggle).ToBeVisibleAsync();
        await Assertions.Expect(productsLink).ToBeHiddenAsync();
        await toggle.ClickAsync();
        await Assertions.Expect(productsLink).ToBeVisibleAsync();

        // Move from the product list to the variant list, find the variant by SKU, and open it.
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Variants", Exact = true }).ClickAsync();
        await page.Locator("#variant-search").FillAsync(sku);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Search", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Rowheader, new PageGetByRoleOptions { Name = sku }))
            .ToBeVisibleAsync();
        await AssertNoHorizontalScrollAsync(page);

        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = $"Edit variant {sku}" }).ClickAsync();
        await page.WaitForURLAsync(new Regex($"/catalog/variants/{variantId}$"));
        await Assertions.Expect(page.Locator("#variant-finish")).ToBeVisibleAsync();
        await AssertNoHorizontalScrollAsync(page);

        // The edit still saves from a phone-sized screen.
        await page.Locator("#variant-finish").FillAsync("Phone edit");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Save changes" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new LocatorFilterOptions { HasText = "Saved." }))
            .ToBeVisibleAsync();

        Assert.Equal("Phone edit", (await seed.GetVariantAsync(variantId)).Finish);
    }

    private static async Task AssertNoHorizontalScrollAsync(IPage page)
    {
        // Returns an empty string when the page fits; otherwise the widths and the elements that
        // stick out past the right edge, so a failure names the culprit.
        string overflow = await page.EvaluateAsync<string>(
            """
            () => {
                const root = document.documentElement;
                if (root.scrollWidth <= root.clientWidth) { return ""; }
                const culprits = [...document.querySelectorAll("body *")]
                    .filter(e => e.getBoundingClientRect().right > root.clientWidth + 1)
                    .slice(0, 5)
                    .map(e => `${e.tagName.toLowerCase()}${e.id ? "#" + e.id : ""}.${[...e.classList].join(".")}`);
                return `scrollWidth=${root.scrollWidth} clientWidth=${root.clientWidth} wide: ${culprits.join(", ")}`;
            }
            """);
        Assert.True(overflow.Length == 0, $"The page scrolls horizontally at a narrow width: {overflow}");
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";
}
