using System.Globalization;
using System.Text.RegularExpressions;
using BrowserTests.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace BrowserTests;

/// <summary>
/// The shop-floor layout in Chromium: Dashboard advance and layout, the sidebar shell, touch targets, Board columns and
/// the workflow stage stepper. Each test seeds its own uniquely named data and narrows lists to it.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class ShopFloorLayoutSmokeTests
{
    private const int DesktopWidth = 1280;
    private const int TabletWidth = 1000;
    private const int PhoneWidth = 600;
    private const int NarrowWidth = 400;
    private const int ViewportHeight = 800;
    private const double LayoutTolerance = 3;
    private const double MinimumTouchSize = 44;
    private const double MinimumTouchSizeWithRounding = MinimumTouchSize - 0.5;
    private const double SidebarFooterReach = 90;

    private readonly BrowserWorkflowFixture _fixture;

    public ShopFloorLayoutSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    private static string DateInDays(int days) =>
        DateTime.UtcNow.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Dashboard_AdvanceFromNextActions_ShowsNewStageAndMessageWithoutReloadingDashboardAsync()
    {
        // Arrange: one ready line with the earliest target date, so it is among the Dashboard's listed actions.
        string token = Guid.NewGuid().ToString("N")[..8];
        string flow = $"Dash flow {token}";
        await SeedWorkflowAsync(flow, optionalSecondStage: false, waitHoursOfSecondStage: 0);
        (string name, Guid variantId) = await SeedProductAsync("Dash adv", token, "G");
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await page.Locator("#queue-search").FillAsync(token);
        await CreateBatchAsync(page, flow, variantId, name, 2, DateInDays(1));
        int dashboardRequests = 0;
        page.Request += (_, request) =>
        {
            if (new Uri(request.Url).AbsolutePath.TrimEnd('/') == "/api/v1/dashboard")
            {
                Interlocked.Increment(ref dashboardRequests);
            }
        };

        // Act: open the Dashboard and advance the line from the next-actions list.
        await page.GotoAsync($"{_fixture.BaseUrl}/");
        ILocator action = page.Locator("#dash-actions li.dash-action", new PageLocatorOptions { HasTextString = name });
        await Assertions.Expect(action).ToHaveCountAsync(1);
        await action.Locator("button", new LocatorLocatorOptions { HasTextString = "Advance to Sand" }).ClickAsync();

        // Assert: the item shows the new stage, the message names the product and stage, and the dashboard was read once.
        await Assertions.Expect(action).ToContainTextAsync("Sand");
        await Assertions.Expect(action.Locator("button", new LocatorLocatorOptions { HasTextString = "Advance to Finish" })).ToHaveCountAsync(1);
        ILocator message = page.Locator("#dash-advanced");
        await Assertions.Expect(message).ToContainTextAsync(name);
        await Assertions.Expect(message).ToContainTextAsync("Sand");
        await Assertions.Expect(page.Locator("#dash-advance-status")).ToContainTextAsync(name);
        Assert.Equal(1, Volatile.Read(ref dashboardRequests));
    }

    [Fact]
    public async Task Dashboard_Layout_FollowsViewportWidthAsync()
    {
        // Arrange
        await using IBrowserContext context = await _fixture.NewContextAsync(DesktopWidth, ViewportHeight);
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/");
        await Assertions.Expect(page.Locator("#dash-market")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#stat-orders")).ToBeVisibleAsync();

        // Act and assert: three equal columns in one row, the first at the content's left edge.
        await page.SetViewportSizeAsync(DesktopWidth, ViewportHeight);
        Box[] wide = await SectionBoxesAsync(page);
        Box summary = await BoxOfAsync(page.Locator("#stat-orders"));
        Assert.All(wide, box => Assert.InRange(Math.Abs(box.Y - wide[0].Y), 0, LayoutTolerance));
        Assert.True(wide[0].X < wide[1].X && wide[1].X < wide[2].X);
        Assert.InRange(Math.Abs(wide[0].X - summary.X), 0, LayoutTolerance);
        Assert.All(wide, box => Assert.InRange(Math.Abs(box.Width - wide[0].Width), 0, LayoutTolerance));
        Assert.All(wide, box => Assert.InRange(Math.Abs(box.Height - wide[0].Height), 0, LayoutTolerance));

        // Tablet: deadlines and actions share a row; the market is alone on a full-width row below.
        await page.SetViewportSizeAsync(TabletWidth, ViewportHeight);
        Box[] tablet = await SectionBoxesAsync(page);
        Assert.InRange(Math.Abs(tablet[0].Y - tablet[1].Y), 0, LayoutTolerance);
        Assert.True(tablet[0].X < tablet[1].X);
        Assert.InRange(Math.Abs(tablet[0].Width - tablet[1].Width), 0, LayoutTolerance);
        Assert.InRange(Math.Abs(tablet[0].Height - tablet[1].Height), 0, LayoutTolerance);
        Assert.True(tablet[2].Y >= tablet[0].Y + tablet[0].Height - LayoutTolerance);
        Assert.InRange(Math.Abs(tablet[2].X - tablet[0].X), 0, LayoutTolerance);
        Assert.InRange(Math.Abs(tablet[2].Width - (tablet[1].X + tablet[1].Width - tablet[0].X)), 0, LayoutTolerance + 1);

        // Phone: one column.
        await page.SetViewportSizeAsync(PhoneWidth, ViewportHeight);
        Box[] phone = await SectionBoxesAsync(page);
        Assert.All(phone, box => Assert.InRange(Math.Abs(box.X - phone[0].X), 0, LayoutTolerance));
        Assert.All(phone, box => Assert.InRange(Math.Abs(box.Width - phone[0].Width), 0, LayoutTolerance));
        Assert.True(phone[1].Y >= phone[0].Y + phone[0].Height - LayoutTolerance);
        Assert.True(phone[2].Y >= phone[1].Y + phone[1].Height - LayoutTolerance);
    }

    [Fact]
    public async Task Shell_SidebarOnDesktopAndTopBarOnPhone_KeepsSignOutWorkingAsync()
    {
        // Arrange
        await using IBrowserContext context = await _fixture.NewContextAsync(DesktopWidth, ViewportHeight);
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop/workflows");
        await Assertions.Expect(page.Locator("#sidebar-sign-out")).ToBeVisibleAsync();

        // Assert desktop: a full-height sidebar holds the brand and, near its bottom, the user area; no top bar.
        Box sidebar = await BoxOfAsync(page.Locator(".sidebar"));
        Assert.Equal(0, sidebar.X, 1);
        Assert.Equal(0, sidebar.Y, 1);
        Assert.Equal(ViewportHeight, sidebar.Height, 1);
        Box brand = await BoxOfAsync(page.Locator(".sidebar .navbar-brand"));
        Assert.True(IsInside(brand, sidebar));
        Box signOut = await BoxOfAsync(page.Locator("#sidebar-sign-out"));
        Assert.True(IsInside(signOut, sidebar));
        Assert.True(sidebar.Y + sidebar.Height - (signOut.Y + signOut.Height) <= SidebarFooterReach);
        await Assertions.Expect(page.Locator("main > .top-row")).Not.ToBeVisibleAsync();

        // Assert phone: the top bar carries the user area and the sidebar's copy is hidden.
        await page.SetViewportSizeAsync(PhoneWidth, ViewportHeight);
        await Assertions.Expect(page.Locator("main > .top-row")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#topbar-sign-out")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#sidebar-sign-out")).Not.ToBeVisibleAsync();

        // Act: sign out from the phone top bar.
        await page.Locator("#topbar-sign-out").ClickAsync();

        // Assert: back at the login page.
        await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"/login"));
        await Assertions.Expect(page.Locator("#login-email")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Shell_SignOutFromDesktopSidebar_ReturnsToLoginAsync()
    {
        // Arrange
        await using IBrowserContext context = await _fixture.NewContextAsync(DesktopWidth, ViewportHeight);
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop/workflows");

        // Act
        await page.Locator("#sidebar-sign-out").ClickAsync();

        // Assert
        await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"/login"));
        await Assertions.Expect(page.Locator("#login-email")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Workshop_ControlsOnDesktop_MeetTheMinimumTouchTargetSizeAsync()
    {
        // Arrange: one ready line.
        string token = Guid.NewGuid().ToString("N")[..8];
        string flow = $"Touch flow {token}";
        await SeedWorkflowAsync(flow, optionalSecondStage: false, waitHoursOfSecondStage: 0);
        (string name, Guid variantId) = await SeedProductAsync("Touch", token, "H");
        await using IBrowserContext context = await _fixture.NewContextAsync(DesktopWidth, ViewportHeight);
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await page.Locator("#queue-search").FillAsync(token);
        await CreateBatchAsync(page, flow, variantId, name, 1, DateInDays(14));
        ILocator row = RowOf(page, name);
        await row.Locator("label.touch-target-check").ClickAsync();
        await Assertions.Expect(page.Locator("#bulk-bar")).ToBeVisibleAsync();

        // Act: measure each control as a user would click it.
        var targets = new (string Name, ILocator Target)[]
        {
            ("row select checkbox", row.Locator("label.touch-target-check")),
            ("select all", page.Locator("#production-queue thead label.touch-target-check")),
            ("Table view", page.Locator("#view-table")),
            ("Board view", page.Locator("#view-board")),
            ("group switch row", page.Locator(".touch-target-switch")),
            ("row advance", row.Locator("button", new LocatorLocatorOptions { HasTextString = "Advance to" })),
            ("bulk advance", page.Locator("#bulk-advance")),
            ("bulk clear", page.Locator("#bulk-clear")),
            ("sidebar sign out", page.Locator("#sidebar-sign-out")),
        };
        var tooSmall = new List<string>();
        foreach ((string label, ILocator target) in targets)
        {
            Box box = await BoxOfAsync(target);
            if (box.Width < MinimumTouchSizeWithRounding || box.Height < MinimumTouchSizeWithRounding)
            {
                tooSmall.Add($"{label}: {box.Width:0.#}x{box.Height:0.#}");
            }
        }

        // The Board card's quick advance.
        await page.Locator("#view-board").ClickAsync();
        ILocator cardAdvance = CardOf(page, name).Locator("button", new LocatorLocatorOptions { HasTextString = "Advance to" });
        Box cardBox = await BoxOfAsync(cardAdvance);
        if (cardBox.Width < MinimumTouchSizeWithRounding || cardBox.Height < MinimumTouchSizeWithRounding)
        {
            tooSmall.Add($"board card advance: {cardBox.Width:0.#}x{cardBox.Height:0.#}");
        }

        // Assert
        Assert.True(tooSmall.Count == 0, "Controls smaller than 44x44: " + string.Join("; ", tooSmall));
    }

    [Fact]
    public async Task Workshop_BoardColumns_AreSideBySideOnDesktopAndStackedOnPhoneAsync()
    {
        // Arrange: two lines, one moved on to the second stage, so the Board has two columns.
        string token = Guid.NewGuid().ToString("N")[..8];
        string flow = $"Cols flow {token}";
        await SeedWorkflowAsync(flow, optionalSecondStage: false, waitHoursOfSecondStage: 0);
        (string nameA, Guid variantA) = await SeedProductAsync("Cols A", token, "J");
        (string nameB, Guid variantB) = await SeedProductAsync("Cols B", token, "K");
        await using IBrowserContext context = await _fixture.NewContextAsync(DesktopWidth, ViewportHeight);
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await page.Locator("#queue-search").FillAsync(token);
        await CreateBatchAsync(page, flow, variantA, nameA, 1, DateInDays(14));
        await CreateBatchAsync(page, flow, variantB, nameB, 1, DateInDays(14));
        await page.Locator("#view-board").ClickAsync();
        await CardOf(page, nameB).Locator("button", new LocatorLocatorOptions { HasTextString = "Advance to Sand" }).ClickAsync();
        ILocator cut = ColumnOf(page, "Cut");
        ILocator sand = ColumnOf(page, "Sand");
        await Assertions.Expect(sand.Locator("article", new LocatorLocatorOptions { HasTextString = nameB })).ToHaveCountAsync(1);

        // Assert desktop: side by side on one row.
        Box cutWide = await BoxOfAsync(cut);
        Box sandWide = await BoxOfAsync(sand);
        Assert.NotEqual(cutWide.X, sandWide.X);
        Assert.InRange(Math.Abs(cutWide.Y - sandWide.Y), 0, LayoutTolerance);

        // Assert phone: stacked in one column.
        await page.SetViewportSizeAsync(PhoneWidth, ViewportHeight);
        Box cutNarrow = await BoxOfAsync(cut);
        Box sandNarrow = await BoxOfAsync(sand);
        Assert.InRange(Math.Abs(cutNarrow.X - sandNarrow.X), 0, LayoutTolerance);
        Assert.True(sandNarrow.Y >= cutNarrow.Y + cutNarrow.Height - LayoutTolerance);
    }

    [Fact]
    public async Task Workflows_StageStepper_ShowsPillsInOrderWithMarksAndWrapsOnNarrowScreensAsync()
    {
        // Arrange: a workflow whose second stage is timed and third is optional.
        string token = Guid.NewGuid().ToString("N")[..8];
        string flow = $"Stepper flow {token}";
        string[] stageNames = ["Cut parts", "Rest overnight", "Sand smooth", "Apply finish", "Final inspection", "Wrap and pack"];
        await SeedStepperWorkflowAsync(flow, stageNames);
        await using IBrowserContext context = await _fixture.NewContextAsync(DesktopWidth, ViewportHeight);
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop/workflows");
        ILocator row = page.Locator("table[aria-label=Workflows] tbody tr", new PageLocatorOptions { HasTextString = flow });
        await Assertions.Expect(row).ToHaveCountAsync(1);
        ILocator stepper = row.Locator("ol.stage-stepper");

        // Assert: pills in stage order with an arrow after every pill but the last.
        await Assertions.Expect(stepper.Locator(".stage-pill-name")).ToHaveTextAsync(stageNames);
        await Assertions.Expect(stepper.Locator(".stage-arrow")).ToHaveCountAsync(stageNames.Length - 1);
        ILocator optionalPill = stepper.Locator(".stage-pill", new LocatorLocatorOptions { HasTextString = "Sand smooth" });
        Assert.Equal("dashed", await optionalPill.EvaluateAsync<string>("element => getComputedStyle(element).borderTopStyle"));
        ILocator requiredPill = stepper.Locator(".stage-pill", new LocatorLocatorOptions { HasTextString = "Cut parts" });
        Assert.Equal("solid", await requiredPill.EvaluateAsync<string>("element => getComputedStyle(element).borderTopStyle"));
        await Assertions.Expect(stepper.Locator(".stage-pill", new LocatorLocatorOptions { HasTextString = "Rest overnight" }).Locator("svg")).ToHaveCountAsync(1);
        await Assertions.Expect(requiredPill.Locator("svg")).ToHaveCountAsync(0);

        // The Total stages header comes right after Optional.
        string[] headers = [.. await page.Locator("table[aria-label=Workflows] thead th").AllInnerTextsAsync()];
        int optionalIndex = Array.FindIndex(headers, header => header.Trim() == "Optional");
        Assert.True(optionalIndex >= 0);
        Assert.Equal("Total stages", headers[optionalIndex + 1].Trim());

        // Assert narrow: the stepper wraps, the page does not scroll sideways, and no arrow starts a line.
        await page.SetViewportSizeAsync(NarrowWidth, ViewportHeight);
        Assert.False(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth"));
        double[][] tops = await stepper.Locator("li").EvaluateAllAsync<double[][]>(
            "items => items.map(item => [item.querySelector('.stage-pill').getBoundingClientRect().top, (item.querySelector('.stage-arrow')?.getBoundingClientRect().top ?? -1)])");
        Assert.Equal(stageNames.Length, tops.Length);
        Assert.True(tops.Select(pair => pair[0]).Distinct().Count() > 1, "The stepper should wrap on a narrow screen.");
        Assert.All(tops.Where(pair => pair[1] >= 0), pair => Assert.InRange(Math.Abs(pair[1] - pair[0]), 0, 8));
    }

    private static bool IsInside(Box inner, Box outer) =>
        inner.X >= outer.X - 0.5
        && inner.Y >= outer.Y - 0.5
        && inner.X + inner.Width <= outer.X + outer.Width + 0.5
        && inner.Y + inner.Height <= outer.Y + outer.Height + 0.5;

    private static async Task<Box> BoxOfAsync(ILocator locator)
    {
        await Assertions.Expect(locator.First).ToBeVisibleAsync();
        LocatorBoundingBoxResult? box = await locator.First.BoundingBoxAsync();
        Assert.NotNull(box);
        return new Box(box.X, box.Y, box.Width, box.Height);
    }

    private static async Task<Box[]> SectionBoxesAsync(IPage page)
    {
        Box deadlines = await BoxOfAsync(page.Locator("#dash-deadlines"));
        Box actions = await BoxOfAsync(page.Locator("#dash-actions"));
        Box market = await BoxOfAsync(page.Locator("#dash-market"));
        return [deadlines, actions, market];
    }

    private static ILocator RowOf(IPage page, string productName) =>
        page.Locator("#production-queue tr.queue-row", new PageLocatorOptions { HasTextString = productName });

    private static ILocator ColumnOf(IPage page, string stageName) =>
        page.Locator("#queue-board section.queue-board-column", new PageLocatorOptions
        {
            Has = page.Locator(".queue-board-column-name", new PageLocatorOptions { HasTextString = stageName }),
        });

    private static ILocator CardOf(IPage page, string productName) =>
        page.Locator("#queue-board article", new PageLocatorOptions { HasTextString = productName });

    private static async Task CreateBatchAsync(IPage page, string workflowName, Guid variantId, string productName, int quantity, string targetDate)
    {
        if (await page.Locator("#batch-create-form").CountAsync() == 0)
        {
            await page.Locator("#new-batch").ClickAsync();
        }

        await page.Locator("#batch-workflow").SelectOptionAsync(new SelectOptionValue { Label = workflowName });
        await page.Locator("#batch-line-1-variant").SelectOptionAsync(variantId.ToString());
        await page.Locator("#batch-target").FillAsync(targetDate);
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

    private async Task SeedWorkflowAsync(string name, bool optionalSecondStage, int waitHoursOfSecondStage)
    {
        await using PenguinPlankDbContext context = CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = name, ActiveFlag = true };
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(
            new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Cut", SequenceOrder = 1 },
            new WorkflowStage
            {
                Id = Guid.NewGuid(),
                ProductionWorkflowId = workflow.Id,
                Name = "Sand",
                SequenceOrder = 2,
                IsOptional = optionalSecondStage,
                ExpectedWaitHours = waitHoursOfSecondStage,
            },
            new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Finish", SequenceOrder = 3 });
        await context.SaveChangesAsync();
    }

    // The second stage is timed (24 hours) and the third is optional.
    private async Task SeedStepperWorkflowAsync(string name, string[] stageNames)
    {
        await using PenguinPlankDbContext context = CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = name, ActiveFlag = true };
        context.ProductionWorkflows.Add(workflow);
        for (int index = 0; index < stageNames.Length; index++)
        {
            context.WorkflowStages.Add(new WorkflowStage
            {
                Id = Guid.NewGuid(),
                ProductionWorkflowId = workflow.Id,
                Name = stageNames[index],
                SequenceOrder = index + 1,
                ExpectedWaitHours = index == 1 ? 24 : 0,
                IsOptional = index == 2,
            });
        }

        await context.SaveChangesAsync();
    }

    private PenguinPlankDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PenguinPlankDbContext>().UseSqlServer(_fixture.Api.ConnectionString).Options);

    private readonly record struct Box(double X, double Y, double Width, double Height);
}
