using BrowserTests.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;

namespace BrowserTests;

/// <summary>
/// Regression test of the catalog import review in the real Blazor client: after uploading a Shopify export with
/// "Include archived products" unticked, choosing a tracking mode for every Shopify type is saved and enables
/// "Review and apply". Every choice used to be refused as stale while the radio button still looked picked.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class ImportTypeTrackingSmokeTests
{
    private readonly BrowserWorkflowFixture _fixture;

    public ImportTypeTrackingSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Owner_ChoosesTrackingForEveryType_EnablesReviewAndApplyAsync()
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

        ILocator rows = page.Locator("table.import-type-table tbody tr");
        await Assertions.Expect(rows.First).ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = 30_000 });
        ILocator apply = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Review and apply" });
        await Assertions.Expect(apply).ToBeDisabledAsync();

        int count = await rows.CountAsync();
        for (int index = 0; index < count; index++)
        {
            ILocator choice = rows.Nth(index).Locator("input[value='Quantity']");
            await choice.CheckAsync();
            await Assertions.Expect(page.Locator(".import-types-status")).ToContainTextAsync(
                index + 1 == count ? "Every type has a choice." : $"{index + 1} of {count} types have a choice.");
            await Assertions.Expect(rows.Nth(index).Locator("input[value='Quantity']")).ToBeCheckedAsync();
        }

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
