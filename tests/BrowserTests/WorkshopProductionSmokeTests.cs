using BrowserTests.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace BrowserTests;

/// <summary>
/// The Workshop production queue in Chromium against the real API and SQL Server: a new batch appears as a queue row,
/// advancing starts the next stage's wait, the Owner overrides the wait from the details panel, and completing the batch
/// adds the accepted units to stock once. A narrow screen shows the details full width without sideways scrolling.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class WorkshopProductionSmokeTests
{
    private const int NarrowViewportWidth = 390;
    private const int NarrowViewportHeight = 844;
    private readonly BrowserWorkflowFixture _fixture;

    // The server requires a target date for a new batch.
    private static string TargetDate => DateTime.UtcNow.AddDays(14).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public WorkshopProductionSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Workshop_CreateAdvanceOverrideAndComplete_UpdatesQueueAndStockOnceAsync()
    {
        // Arrange: a product, and a workflow whose middle stage has a one-hour wait.
        string token = Guid.NewGuid().ToString("N")[..8];
        string productName = $"Queue board {token}";
        Guid productId = await _fixture.Seed.CreateProductAsync(productName);
        Guid variantId = await _fixture.Seed.CreateVariantAsync(productId, $"QB-{token}");
        string workflowName = $"Queue flow {token}";
        await SeedWorkflowAsync(workflowName);
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act: create the batch from the header's New batch button.
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await page.Locator("#new-batch").ClickAsync();
        await page.Locator("#batch-workflow").SelectOptionAsync(new SelectOptionValue { Label = workflowName });
        await page.Locator("#batch-line-1-variant").SelectOptionAsync(variantId.ToString());
        await page.Locator("#batch-target").FillAsync(TargetDate);
        await page.Locator("#batch-line-1-quantity").FillAsync("3");
        await page.Locator("#batch-create-form button[type=submit]").ClickAsync();
        await Assertions.Expect(page.Locator("#workshop-toast")).ToContainTextAsync("Batch created.");

        // Assert: one row for the new line, at the first stage, with its advance action named.
        await page.Locator("#queue-search").FillAsync(token);
        ILocator row = page.Locator("#production-queue tr.queue-row");
        await Assertions.Expect(row).ToHaveCountAsync(1);
        await Assertions.Expect(row).ToContainTextAsync(productName);
        await Assertions.Expect(row).ToContainTextAsync("3 units");
        await Assertions.Expect(row).ToContainTextAsync("Cut");
        await Assertions.Expect(row).ToContainTextAsync("Stock");

        // Advancing moves the line into Glue Up, whose wait now blocks the next advance; the panel stays closed.
        await row.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = $"Advance QB-{token}" }).ClickAsync();
        await Assertions.Expect(page.Locator("#workshop-toast")).ToContainTextAsync($"Advanced 3 units of {productName} to Glue Up.");
        await Assertions.Expect(row).ToContainTextAsync("Glue Up");
        await Assertions.Expect(row).ToContainTextAsync("left");
        await Assertions.Expect(page.Locator("#production-details")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("#quick-waiting")).ToContainTextAsync("3 units");
        await Assertions.Expect(page.Locator("#quick-readytoadvance")).ToContainTextAsync("0 units");
        await page.Locator("#queue-grouped").CheckAsync();
        await Assertions.Expect(page.Locator("tr.queue-group")).ToContainTextAsync($"{workflowName} · Glue Up · 3 units");
        await page.Locator("#queue-grouped").UncheckAsync();

        // The Owner overrides the wait from the details panel.
        await row.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Override the wait" }).ClickAsync();
        ILocator panel = page.Locator("#production-details");
        await Assertions.Expect(panel.Locator("#details-stages li")).ToHaveCountAsync(3);
        await panel.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Override wait and advance to Finish" }).ClickAsync();
        await panel.GetByLabel("Override reason (required)").FillAsync("Glue set early");
        await panel.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Confirm advance to Finish" }).ClickAsync();
        await Assertions.Expect(page.Locator("#workshop-toast")).ToContainTextAsync("to Finish.");
        await Assertions.Expect(row).ToContainTextAsync("Complete batch");
        await Assertions.Expect(page.Locator("#queue-search")).ToHaveValueAsync(token);

        // Completing the batch adds the accepted units to stock, once.
        await Assertions.Expect(panel.Locator("#details-completion")).ToContainTextAsync("Accepted units are added to finished stock");
        await panel.Locator("#details-completion button", new LocatorLocatorOptions { HasTextString = "Complete batch" }).ClickAsync();
        await panel.Locator("#details-completion input[id$='-accepted']").FillAsync("3");
        await panel.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Confirm completion" }).ClickAsync();
        await Assertions.Expect(page.Locator("#workshop-toast")).ToContainTextAsync("Batch completed: 3 accepted");
        await Assertions.Expect(row).ToHaveCountAsync(0);
        await Assertions.Expect(panel).ToHaveCountAsync(0);
        Assert.Equal(3, await StockAsync(variantId));
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#production-total")).ToBeVisibleAsync();
        Assert.Equal(3, await StockAsync(variantId));
    }

    [Fact]
    public async Task Workshop_NarrowScreen_ShowsDetailsFullWidthWithoutSidewaysScrollAsync()
    {
        string token = Guid.NewGuid().ToString("N")[..8];
        Guid productId = await _fixture.Seed.CreateProductAsync($"Narrow board {token}");
        Guid variantId = await _fixture.Seed.CreateVariantAsync(productId, $"NB-{token}");
        string workflowName = $"Narrow flow {token}";
        await SeedWorkflowAsync(workflowName);
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(NarrowViewportWidth, NarrowViewportHeight);
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await page.Locator("#new-batch").ClickAsync();
        await page.Locator("#batch-workflow").SelectOptionAsync(new SelectOptionValue { Label = workflowName });
        await page.Locator("#batch-line-1-variant").SelectOptionAsync(variantId.ToString());
        await page.Locator("#batch-target").FillAsync(TargetDate);
        await page.Locator("#batch-line-1-quantity").FillAsync("2");
        await page.Locator("#batch-create-form button[type=submit]").ClickAsync();
        await Assertions.Expect(page.Locator("#workshop-toast")).ToContainTextAsync("Batch created.");
        await page.Locator("#queue-search").FillAsync(token);

        await page.Locator("#production-queue tr.queue-row .queue-product").ClickAsync();

        ILocator panel = page.Locator("#production-details");
        await Assertions.Expect(panel).ToBeVisibleAsync();
        LocatorBoundingBoxResult? box = await panel.BoundingBoxAsync();
        Assert.NotNull(box);
        Assert.Equal(NarrowViewportWidth, box.Width, 1.0);
        await page.Locator("#production-details-close").ClickAsync();
        await Assertions.Expect(panel).ToHaveCountAsync(0);
        int overflow = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - window.innerWidth");
        Assert.True(overflow <= 0, $"The page scrolls sideways by {overflow} px.");
    }

    private async Task SeedWorkflowAsync(string name)
    {
        await using PenguinPlankDbContext context = CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = name, ActiveFlag = true };
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(
            new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Cut", SequenceOrder = 1 },
            new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue Up", SequenceOrder = 2, ExpectedWaitHours = 1 },
            new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Finish", SequenceOrder = 3 });
        await context.SaveChangesAsync();
    }

    private async Task<int> StockAsync(Guid variantId)
    {
        await using PenguinPlankDbContext context = CreateContext();
        return await context.InventoryBalances.Where(balance => balance.VariantId == variantId).SumAsync(balance => balance.Quantity);
    }

    private PenguinPlankDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PenguinPlankDbContext>().UseSqlServer(_fixture.Api.ConnectionString).Options);
}
