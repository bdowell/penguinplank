using BrowserTests.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;

namespace BrowserTests;

/// <summary>
/// Regression test of the catalog import review in the real Blazor client: after uploading a Shopify export, the review
/// asks for no tracking mode (every imported variant is quantity-tracked, as Shopify counts stock per variant) and
/// "Review and apply" is enabled for the default selection.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class ImportReviewSmokeTests
{
    private readonly BrowserWorkflowFixture _fixture;

    public ImportReviewSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Owner_UploadsExport_EnablesReviewAndApplyWithoutTrackingChoiceAsync()
    {
        string account = $"shop-{Guid.NewGuid():N}"[..20] + ".myshopify.com";
        DbContextOptions<PenguinPlankDbContext> options = new DbContextOptionsBuilder<PenguinPlankDbContext>()
            .UseSqlServer(_fixture.Api.ConnectionString)
            .Options;
        await using (PenguinPlankDbContext context = new(options))
        {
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

        await using IBrowserContext browser = await _fixture.NewContextAsync();
        IPage page = await browser.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/catalog/import");
        await page.Locator("#import-connection").SelectOptionAsync(new SelectOptionValue { Label = account });
        await page.Locator("#import-unit").FillAsync("each");
        await page.Locator("#import-file").SetInputFilesAsync(FindFixture());
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Upload and preview" }).ClickAsync();

        ILocator apply = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Review and apply" });
        await Assertions.Expect(apply).ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = 30_000 });
        await Assertions.Expect(page.Locator("table.import-type-table")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByText("Serialized")).ToHaveCountAsync(0);
        await Assertions.Expect(apply).ToBeEnabledAsync();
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
