using System.Globalization;
using System.Text.RegularExpressions;
using BrowserTests.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace BrowserTests;

/// <summary>
/// The Workshop's bulk advance, Board view and keyboard-only operation in Chromium against the real API and SQL Server.
/// Each test seeds its own uniquely named products and batches and narrows the queue to them with the search box.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class WorkshopBulkAndBoardSmokeTests
{
    private const string StaffPassword = "Staff!Browser#2025";
    private const string CherryName = "Cherry";
    private const int MaximumTabPresses = 80;

    private readonly BrowserWorkflowFixture _fixture;

    public WorkshopBulkAndBoardSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    // The server requires a target date for a new batch.
    private static string TargetDate => DateTime.UtcNow.AddDays(14).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Workshop_BulkAdvanceTwoSelectedLines_AdvancesBothAndClearsTheirSelectionAsync()
    {
        // Arrange: two ready lines (the first made of Cherry) and one line waiting at a timed stage.
        string token = Guid.NewGuid().ToString("N")[..8];
        string plainFlow = $"Bulk flow {token}";
        string waitFlow = $"Bulk wait flow {token}";
        await SeedWorkflowAsync(plainFlow, waitHoursOfSecondStage: null);
        await SeedWorkflowAsync(waitFlow, waitHoursOfSecondStage: 1);
        (string nameA, Guid variantA) = await SeedProductAsync("Bulk A", token, "A");
        (string nameB, Guid variantB) = await SeedProductAsync("Bulk B", token, "B");
        (string nameC, Guid variantC) = await SeedProductAsync("Bulk C", token, "C");
        await SeedCherryAsync(variantA);
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await page.Locator("#queue-search").FillAsync(token);
        await CreateBatchAsync(page, plainFlow, variantA, nameA, 2);
        await CreateBatchAsync(page, plainFlow, variantB, nameB, 3);
        await CreateBatchAsync(page, waitFlow, variantC, nameC, 1);
        ILocator rowA = RowOf(page, nameA);
        ILocator rowB = RowOf(page, nameB);
        ILocator rowC = RowOf(page, nameC);
        await rowC.Locator("button", new LocatorLocatorOptions { HasTextString = "Advance to Rest" }).ClickAsync();
        await Assertions.Expect(StageOf(rowC)).ToHaveTextAsync("Rest");

        // The Cherry variant shows its wood badge on the row (Requirement 2).
        await Assertions.Expect(rowA.Locator(".wood-badge.wood-cherry")).ToHaveTextAsync(CherryName);
        await Assertions.Expect(rowB.Locator(".wood-badge")).ToHaveCountAsync(0);

        // Act: select the two ready lines and the waiting one; the bar shows what would happen.
        await rowA.Locator("input[type=checkbox]").CheckAsync();
        await rowB.Locator("input[type=checkbox]").CheckAsync();
        await rowC.Locator("input[type=checkbox]").CheckAsync();
        ILocator bar = page.Locator("#bulk-bar");
        await Assertions.Expect(bar).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#bulk-plan")).ToContainTextAsync("2 will advance, 1 skipped");
        await Assertions.Expect(page.Locator("#bulk-skipped")).ToContainTextAsync("1 waiting");
        await Assertions.Expect(page.Locator("#bulk-advance")).ToContainTextAsync("Advance 2 lines");
        await page.Locator("#bulk-advance").ClickAsync();

        // Assert: both ready lines moved to the next stage, their selection is cleared, and the waiting line stayed.
        await Assertions.Expect(StageOf(rowA)).ToHaveTextAsync("Sand");
        await Assertions.Expect(StageOf(rowB)).ToHaveTextAsync("Sand");
        await Assertions.Expect(StageOf(rowC)).ToHaveTextAsync("Rest");
        await Assertions.Expect(rowA.Locator("input[type=checkbox]")).Not.ToBeCheckedAsync();
        await Assertions.Expect(rowB.Locator("input[type=checkbox]")).Not.ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("#bulk-status")).ToContainTextAsync("Advanced");
        await page.ReloadAsync();
        await page.Locator("#queue-search").FillAsync(token);
        await Assertions.Expect(StageOf(RowOf(page, nameA))).ToHaveTextAsync("Sand");
        await Assertions.Expect(StageOf(RowOf(page, nameB))).ToHaveTextAsync("Sand");
        await Assertions.Expect(StageOf(RowOf(page, nameC))).ToHaveTextAsync("Rest");
    }

    [Fact]
    public async Task Workshop_BoardView_ShowsColumnsAndQuickAdvanceMovesTheCardAsync()
    {
        // Arrange: one Cherry line at the first stage of a workflow without waits.
        string token = Guid.NewGuid().ToString("N")[..8];
        string flow = $"Board flow {token}";
        await SeedWorkflowAsync(flow, waitHoursOfSecondStage: null);
        (string name, Guid variantId) = await SeedProductAsync("Board", token, "D");
        await SeedCherryAsync(variantId);
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await page.Locator("#queue-search").FillAsync(token);
        await CreateBatchAsync(page, flow, variantId, name, 4);

        // Act: switch to the Board.
        await page.Locator("#view-board").ClickAsync();

        // Assert: the address carries the view, and the line is a card under its stage header with its wood badge.
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("view=board"));
        await Assertions.Expect(page.Locator("#queue-board")).ToBeVisibleAsync();
        ILocator cutColumn = ColumnOf(page, "Cut");
        await Assertions.Expect(cutColumn.Locator(".queue-board-column-name")).ToHaveTextAsync("Cut");
        ILocator card = CardOf(page, name);
        await Assertions.Expect(card).ToHaveCountAsync(1);
        await Assertions.Expect(cutColumn.Locator("article", new LocatorLocatorOptions { HasTextString = name })).ToHaveCountAsync(1);
        await Assertions.Expect(card.Locator(".wood-badge.wood-cherry")).ToHaveTextAsync(CherryName);

        // Quick-advance from the card: it moves into the next column.
        await card.Locator("button", new LocatorLocatorOptions { HasTextString = "Advance to Sand" }).ClickAsync();
        ILocator sandColumn = ColumnOf(page, "Sand");
        await Assertions.Expect(sandColumn.Locator("article", new LocatorLocatorOptions { HasTextString = name })).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#queue-board section.queue-board-column", new PageLocatorOptions { HasTextString = "Cut" })).ToHaveCountAsync(0);

        // Switching back to the Table shows the same line at its new stage.
        await page.Locator("#view-table").ClickAsync();
        await Assertions.Expect(page).Not.ToHaveURLAsync(new Regex("view=board"));
        await Assertions.Expect(page.Locator("#queue-board")).ToHaveCountAsync(0);
        await Assertions.Expect(StageOf(RowOf(page, name))).ToHaveTextAsync("Sand");
    }

    [Fact]
    public async Task Workshop_KeyboardOnly_SelectsRowAndAdvancesFromBulkBarAsync()
    {
        // Arrange: one ready line.
        string token = Guid.NewGuid().ToString("N")[..8];
        string flow = $"Keys flow {token}";
        await SeedWorkflowAsync(flow, waitHoursOfSecondStage: null);
        (string name, Guid variantId) = await SeedProductAsync("Keys", token, "E");
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await page.Locator("#queue-search").FillAsync(token);
        await CreateBatchAsync(page, flow, variantId, name, 2);
        ILocator row = RowOf(page, name);
        ILocator checkbox = row.Locator("input[type=checkbox]");

        // Act: focus the row checkbox, toggle it with Space, Tab to the bar's Advance button and press Enter.
        await checkbox.FocusAsync();
        await page.Keyboard.PressAsync("Space");
        await Assertions.Expect(checkbox).ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("#bulk-advance")).ToContainTextAsync("Advance 1 line");
        await TabToAsync(page, "bulk-advance");
        await page.Keyboard.PressAsync("Enter");

        // Assert: the line advanced and its selection cleared, with no mouse use.
        await Assertions.Expect(StageOf(row)).ToHaveTextAsync("Sand");
        await Assertions.Expect(checkbox).Not.ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("#bulk-bar")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Workshop_StaffViewingQueue_SeesWoodBadgeAndNoCostWordsAsync()
    {
        // Arrange: the Owner creates a Cherry line; a Staff user then opens the Workshop.
        string token = Guid.NewGuid().ToString("N")[..8];
        string flow = $"Staff flow {token}";
        await SeedWorkflowAsync(flow, waitHoursOfSecondStage: null);
        (string name, Guid variantId) = await SeedProductAsync("Staff view", token, "F");
        await SeedCherryAsync(variantId);
        await using (IBrowserContext ownerContext = await _fixture.NewContextAsync())
        {
            IPage ownerPage = await ownerContext.NewPageAsync();
            await _fixture.SignInAsync(ownerPage, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
            await ownerPage.GotoAsync($"{_fixture.BaseUrl}/workshop");
            await ownerPage.Locator("#queue-search").FillAsync(token);
            await CreateBatchAsync(ownerPage, flow, variantId, name, 1);
        }

        string staffEmail = $"staff-{token}@example.test";
        await _fixture.Seed.CreateStaffAsync(staffEmail, StaffPassword);
        await using IBrowserContext staffContext = await _fixture.NewContextAsync();
        IPage page = await staffContext.NewPageAsync();
        await _fixture.SignInAsync(page, staffEmail, StaffPassword);

        // Act
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await page.Locator("#queue-search").FillAsync(token);

        // Assert: the wood badge shows, and the queue never mentions cost, price or margin.
        ILocator row = RowOf(page, name);
        await Assertions.Expect(row.Locator(".wood-badge.wood-cherry")).ToHaveTextAsync(CherryName);
        string queueText = await page.Locator("#production-queue").InnerTextAsync();
        Assert.DoesNotMatch(new Regex(@"\b(cost|price|margin)", RegexOptions.IgnoreCase), queueText);
    }

    private static ILocator RowOf(IPage page, string productName) =>
        page.Locator("#production-queue tr.queue-row", new PageLocatorOptions { HasTextString = productName });

    // The stage name is the bold line of the "Workflow · stage" cell, the fourth column (after the selection column).
    private static ILocator StageOf(ILocator row) => row.Locator("td:nth-child(4) .fw-semibold");

    private static ILocator ColumnOf(IPage page, string stageName) =>
        page.Locator("#queue-board section.queue-board-column", new PageLocatorOptions
        {
            Has = page.Locator(".queue-board-column-name", new PageLocatorOptions { HasTextString = stageName }),
        });

    private static ILocator CardOf(IPage page, string productName) =>
        page.Locator("#queue-board article", new PageLocatorOptions { HasTextString = productName });

    private static async Task TabToAsync(IPage page, string elementId)
    {
        for (int press = 0; press < MaximumTabPresses; press++)
        {
            await page.Keyboard.PressAsync("Tab");
            string? focused = await page.EvaluateAsync<string?>("() => document.activeElement?.id ?? null");
            if (focused == elementId)
            {
                return;
            }
        }

        throw new InvalidOperationException($"Tab never reached #{elementId} within {MaximumTabPresses} presses.");
    }

    private static async Task CreateBatchAsync(IPage page, string workflowName, Guid variantId, string productName, int quantity)
    {
        if (await page.Locator("#batch-create-form").CountAsync() == 0)
        {
            await page.Locator("#new-batch").ClickAsync();
        }

        await page.Locator("#batch-workflow").SelectOptionAsync(new SelectOptionValue { Label = workflowName });
        await page.Locator("#batch-line-1-variant").SelectOptionAsync(variantId.ToString());
        await page.Locator("#batch-target").FillAsync(TargetDate);
        await page.Locator("#batch-line-1-quantity").FillAsync(quantity.ToString(CultureInfo.InvariantCulture));
        await page.Locator("#batch-create-form button[type=submit]").ClickAsync();
        await Assertions.Expect(RowOf(page, productName)).ToHaveCountAsync(1);
    }

    private async Task<(string ProductName, Guid VariantId)> SeedProductAsync(string label, string token, string skuPrefix)
    {
        string productName = $"{label} {token}";
        Guid productId = await _fixture.Seed.CreateProductAsync(productName);
        Guid variantId = await _fixture.Seed.CreateVariantAsync(productId, $"{skuPrefix}-{token}");
        return (productName, variantId);
    }

    private async Task SeedWorkflowAsync(string name, int? waitHoursOfSecondStage)
    {
        await using PenguinPlankDbContext context = CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = name, ActiveFlag = true };
        context.ProductionWorkflows.Add(workflow);
        string secondStage = waitHoursOfSecondStage is null ? "Sand" : "Rest";
        context.WorkflowStages.AddRange(
            new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Cut", SequenceOrder = 1 },
            new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = secondStage, SequenceOrder = 2, ExpectedWaitHours = waitHoursOfSecondStage ?? 0 },
            new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Finish", SequenceOrder = 3 });
        await context.SaveChangesAsync();
    }

    private async Task SeedCherryAsync(Guid variantId)
    {
        await using PenguinPlankDbContext context = CreateContext();
        WoodSpecies? species = await context.WoodSpecies.FirstOrDefaultAsync(wood => wood.Name == CherryName);
        if (species is null)
        {
            species = new WoodSpecies { Id = Guid.NewGuid(), Name = CherryName, ActiveFlag = true };
            context.WoodSpecies.Add(species);
        }

        context.VariantWoods.Add(new VariantWood { VariantId = variantId, WoodSpeciesId = species.Id, Proportion = 100m });
        await context.SaveChangesAsync();
    }

    private PenguinPlankDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PenguinPlankDbContext>().UseSqlServer(_fixture.Api.ConnectionString).Options);
}
