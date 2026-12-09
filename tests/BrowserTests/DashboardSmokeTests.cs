using BrowserTests.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;

namespace BrowserTests;

/// <summary>
/// The dashboard in Chromium against the real API and SQL Server: lines of several batches for one order make one
/// deadline, orders sharing a ship date stay separate, canceled batches are left out, and each summary opens a screen
/// filtered to the same records it counts. A narrow screen stacks the deadlines first without sideways scrolling.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class DashboardSmokeTests
{
    private const int NarrowViewportWidth = 390;
    private const int NarrowViewportHeight = 844;
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);
    private readonly BrowserWorkflowFixture _fixture;

    public DashboardSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Dashboard_OrdersAndProduction_GroupByOrderAndMatchTheLinkedScreensAsync()
    {
        // Arrange: two orders shipping today; order A has two batches (and a canceled one), order B one, plus stock work.
        string token = Guid.NewGuid().ToString("N")[..8];
        Guid productId = await _fixture.Seed.CreateProductAsync($"Dash board {token}");
        Guid variantId = await _fixture.Seed.CreateVariantAsync(productId, $"DB-{token}");
        (Guid orderA, Guid orderB) = await SeedAsync(token, variantId);
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act
        await page.GotoAsync($"{_fixture.BaseUrl}/");
        await Assertions.Expect(page.Locator("#stat-units .dash-stat-value")).Not.ToHaveTextAsync("Unavailable");
        if (await page.Locator("#dash-deadlines-all").CountAsync() > 0)
        {
            await page.Locator("#dash-deadlines-all").ClickAsync();
        }

        // Assert: one entry per order, with that order's units across batches; the canceled batch is not counted.
        ILocator entryA = page.Locator($"#deadline-order-{orderA:N}");
        ILocator entryB = page.Locator($"#deadline-order-{orderB:N}");
        await Assertions.Expect(entryA).ToHaveCountAsync(1);
        await Assertions.Expect(entryB).ToHaveCountAsync(1);
        await Assertions.Expect(entryA).ToContainTextAsync($"Faire order DA-{token}");
        await Assertions.Expect(entryA).ToContainTextAsync("Ships by");
        await Assertions.Expect(entryA).ToContainTextAsync("5 units in production");
        await Assertions.Expect(entryA).ToContainTextAsync("3 ready to advance");
        await Assertions.Expect(entryA).ToContainTextAsync("2 waiting");
        await Assertions.Expect(entryB).ToContainTextAsync("1 unit in production");
        Assert.DoesNotContain("market", await entryA.InnerTextAsync(), StringComparison.OrdinalIgnoreCase);
        await Assertions.Expect(page.Locator("#dash-deadlines li[id^='deadline-stock-']").First).ToContainTextAsync("Target");

        // Each summary opens a screen filtered to the same records it counts.
        string orders = await page.Locator("#stat-orders .dash-stat-value").InnerTextAsync();
        string units = await page.Locator("#stat-units .dash-stat-value").InnerTextAsync();
        string ready = await page.Locator("#stat-ready .dash-stat-value").InnerTextAsync();
        string waiting = await page.Locator("#stat-waiting .dash-stat-value").InnerTextAsync();
        int orderCount = int.Parse(orders.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(2, orderCount);

        // The dashboard API is rate limited, so the links are read once and opened directly.
        string unitsHref = (await page.Locator("#stat-units").GetAttributeAsync("href"))!;
        string readyHref = (await page.Locator("#stat-ready").GetAttributeAsync("href"))!;
        string waitingHref = (await page.Locator("#stat-waiting").GetAttributeAsync("href"))!;
        string orderHref = (await page.Locator($"#deadline-order-{orderA:N} a").First.GetAttributeAsync("href"))!;
        Assert.Equal($"order-planning/faire/{orderA:D}", orderHref);

        await page.Locator("#stat-orders").ClickAsync();
        await Assertions.Expect(page.Locator("#plan-heading")).ToContainTextAsync($"All open orders ({orderCount})");
        await Assertions.Expect(page.Locator("#filter-ship-from")).Not.ToHaveValueAsync(string.Empty);

        await page.GotoAsync($"{_fixture.BaseUrl}/{unitsHref}");
        await Assertions.Expect(page.Locator("#production-total")).ToContainTextAsync($"{units} in production");

        await page.GotoAsync($"{_fixture.BaseUrl}/{readyHref}");
        await Assertions.Expect(page.Locator("#quick-readytoadvance")).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(page.Locator("#quick-readytoadvance")).ToContainTextAsync(ready);

        await page.GotoAsync($"{_fixture.BaseUrl}/{waitingHref}");
        await Assertions.Expect(page.Locator("#quick-waiting")).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(page.Locator("#quick-waiting")).ToContainTextAsync(waiting);
    }

    [Fact]
    public async Task Dashboard_NarrowScreen_StacksDeadlinesFirstWithoutSidewaysScrollAsync()
    {
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(NarrowViewportWidth, NarrowViewportHeight);
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        await page.GotoAsync($"{_fixture.BaseUrl}/");
        await Assertions.Expect(page.Locator("#dash-market")).ToBeVisibleAsync();

        LocatorBoundingBoxResult? deadlines = await page.Locator("#dash-deadlines").BoundingBoxAsync();
        LocatorBoundingBoxResult? actions = await page.Locator("#dash-actions").BoundingBoxAsync();
        LocatorBoundingBoxResult? market = await page.Locator("#dash-market").BoundingBoxAsync();
        Assert.NotNull(deadlines);
        Assert.NotNull(actions);
        Assert.NotNull(market);
        Assert.True(deadlines.Y < actions.Y && actions.Y < market.Y, "Deadlines, then next actions, then the market.");
        int overflow = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - window.innerWidth");
        Assert.True(overflow <= 0, $"The page scrolls sideways by {overflow} px.");
    }

    private async Task<(Guid OrderA, Guid OrderB)> SeedAsync(string token, Guid variantId)
    {
        await using PenguinPlankDbContext context = new(new DbContextOptionsBuilder<PenguinPlankDbContext>().UseSqlServer(_fixture.Api.ConnectionString).Options);

        // Browser tests share one database, so other open orders are closed to keep the order count to these two.
        await context.FaireOrders.Where(order => order.ShippedAtUtc == null).ExecuteUpdateAsync(setters => setters.SetProperty(order => order.ShippedAtUtc, DateTimeOffset.UtcNow));
        DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, s_zone).DateTime);
        Guid orderA = Guid.NewGuid();
        Guid orderB = Guid.NewGuid();
        foreach ((Guid id, string number) in new[] { (orderA, $"DA-{token}"), (orderB, $"DB-{token}") })
        {
            context.FaireOrders.Add(new FaireOrder { Id = id, OrderNumber = number, OrderDate = today.AddDays(-7), ShipDate = today });
            context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = id, Position = 0, Description = "Board", Quantity = 6, UnitPrice = 10, VariantId = variantId });
        }

        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Dash flow {token}", ActiveFlag = true };
        WorkflowStage cut = new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Cut", SequenceOrder = 1 };
        WorkflowStage glue = new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue Up", SequenceOrder = 2, ExpectedWaitHours = 1 };
        WorkflowStage finish = new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Finish", SequenceOrder = 3 };
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(cut, glue, finish);
        DateTimeOffset target = LocalDateConverter.ToStoredValue(today, s_zone);

        void AddBatch(Guid? orderId, string? number, string status, params (int Quantity, Guid Stage, DateTimeOffset? Wait)[] lines)
        {
            var batch = new ProductionBatch
            {
                Id = Guid.NewGuid(),
                ProductionWorkflowId = workflow.Id,
                VariantId = variantId,
                PlannedQuantity = lines.Sum(line => line.Quantity),
                TargetDate = target,
                Status = status,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                SourceOrderChannel = orderId is null ? null : "Faire",
                SourceOrderId = orderId,
                SourceOrderNumber = number,
            };
            context.ProductionBatches.Add(batch);
            foreach ((int quantity, Guid stage, DateTimeOffset? wait) in lines)
            {
                context.ProductionBatchLines.Add(new ProductionBatchLine
                {
                    Id = Guid.NewGuid(),
                    ProductionBatchId = batch.Id,
                    VariantId = variantId,
                    PlannedQuantity = quantity,
                    CurrentStageId = stage,
                    WaitUntilUtc = wait,
                    Disposition = status == BatchRemovalPolicy.CanceledBatchStatus ? LineDispositions.Canceled : BatchCreationPolicy.InitialLineDisposition,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                });
            }
        }

        AddBatch(orderA, $"DA-{token}", BatchCreationPolicy.InitialBatchStatus, (3, cut.Id, null));
        AddBatch(orderA, $"DA-{token}", BatchCreationPolicy.InitialBatchStatus, (2, glue.Id, DateTimeOffset.UtcNow.AddHours(1)));
        AddBatch(orderA, $"DA-{token}", BatchRemovalPolicy.CanceledBatchStatus, (7, cut.Id, null));
        AddBatch(orderB, $"DB-{token}", BatchCreationPolicy.InitialBatchStatus, (1, cut.Id, null));
        AddBatch(null, null, BatchCreationPolicy.InitialBatchStatus, (4, finish.Id, null));
        await context.SaveChangesAsync();
        return (orderA, orderB);
    }
}
