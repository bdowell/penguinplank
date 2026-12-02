using System.Text.RegularExpressions;
using BrowserTests.Hosting;
using Microsoft.Playwright;

namespace BrowserTests;

/// <summary>
/// Smoke test of the workflow editor and optional stages in the real Blazor client: the Owner creates a workflow with
/// an optional stage, and the New batch form then offers that stage as a checkbox while required stages stay fixed.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class WorkflowEditorSmokeTests
{
    private readonly BrowserWorkflowFixture _fixture;

    public WorkflowEditorSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Owner_CreatesWorkflowWithOptionalStage_AndNewBatchFormOffersItAsync()
    {
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        string name = $"Bat holders {Guid.NewGuid():N}"[..20];

        await page.GotoAsync($"{_fixture.BaseUrl}/workshop/workflows/new");
        await page.Locator("#workflow-name").FillAsync(name);
        await page.Locator("#stage-name-1").FillAsync("CNC cutting");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Add stage" }).ClickAsync();
        await page.Locator("#stage-name-2").FillAsync("Router roundover");
        await page.Locator("#stage-optional-2").CheckAsync();
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Add stage" }).ClickAsync();
        await page.Locator("#stage-name-3").FillAsync("Ready");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Create workflow" }).ClickAsync();

        await page.WaitForURLAsync(new Regex(@"/workshop/workflows/[0-9a-f-]{36}$"));
        await Assertions.Expect(page.Locator("#stage-name-2")).ToHaveValueAsync("Router roundover");
        await Assertions.Expect(page.Locator("#stage-optional-2")).ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("#stage-optional-1")).Not.ToBeCheckedAsync();

        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Create a batch" }).ClickAsync();
        await page.Locator("#batch-workflow").SelectOptionAsync(new SelectOptionValue { Label = name });

        ILocator optional = page.GetByLabel("Router roundover", new PageGetByLabelOptions { Exact = false });
        ILocator required = page.GetByLabel("CNC cutting", new PageGetByLabelOptions { Exact = false });
        await Assertions.Expect(optional).ToBeCheckedAsync();
        await Assertions.Expect(optional).ToBeEnabledAsync();
        await Assertions.Expect(required).ToBeCheckedAsync();
        await Assertions.Expect(required).ToBeDisabledAsync();
        await optional.UncheckAsync();
        await Assertions.Expect(optional).Not.ToBeCheckedAsync();
    }
}
