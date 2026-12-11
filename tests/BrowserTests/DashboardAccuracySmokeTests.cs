using BrowserTests.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Production;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;

namespace BrowserTests;

/// <summary>
/// Dashboard accuracy in Chromium against the real API and SQL Server: more than 200 batches and variants are all counted
/// and named, a retailer name entered by hand shows on the order and the dashboard, a stock batch linked to an event shows
/// as that event's preparation with its date labeled, and Staff see order deadlines without Owner-only links.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class DashboardAccuracySmokeTests
{
    private const int ManyRecords = 210;
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);
    private readonly BrowserWorkflowFixture _fixture;

    public DashboardAccuracySmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Dashboard_MoreThanTwoHundredBatchesAndVariants_AreAllCountedAndNamedAsync()
    {
        string token = Guid.NewGuid().ToString("N")[..8];
        (Guid workflowId, Guid cutId) = await SeedWorkflowAsync(token);
        string lastProduct = await SeedManyAsync(token, workflowId, cutId);
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        await page.GotoAsync($"{_fixture.BaseUrl}/");
        ILocator units = page.Locator("#stat-units .dash-stat-value");
        await Assertions.Expect(units).Not.ToHaveTextAsync("Unavailable", new LocatorAssertionsToHaveTextOptions { Timeout = 60_000 });
        int dashboardUnits = int.Parse((await units.InnerTextAsync()).Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(dashboardUnits >= ManyRecords, $"Expected at least {ManyRecords} units, saw {dashboardUnits}.");
        await ExpectNoStaleBannerAsync(page);

        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await Assertions.Expect(page.Locator("#production-total")).ToContainTextAsync($"{dashboardUnits} units in production", new LocatorAssertionsToContainTextOptions { Timeout = 60_000 });
        await page.Locator("#queue-search").FillAsync(lastProduct);
        ILocator row = page.Locator("#production-queue tr.queue-row");
        await Assertions.Expect(row).ToHaveCountAsync(1);
        await Assertions.Expect(row).ToContainTextAsync(lastProduct);
    }

    private static async Task ExpectNoStaleBannerAsync(IPage page)
    {
        try
        {
            await Assertions.Expect(page.Locator("#dash-stale")).ToHaveCountAsync(0);
        }
        catch (PlaywrightException)
        {
            // Name the reason the page gives (for example a rate-limited request) so a failure explains itself.
            IReadOnlyList<string> reasons = await page.Locator("#dash-stale").AllInnerTextsAsync();
            Assert.Fail($"The dashboard showed its stale-data banner: {string.Join(" | ", reasons)}");
        }
    }
    [Fact]
    public async Task Dashboard_RetailerNamesEventPreparationAndStaffAccessAsync()
    {
        string token = Guid.NewGuid().ToString("N")[..8];
        Guid productId = await _fixture.Seed.CreateProductAsync($"Accuracy board {token}");
        Guid variantId = await _fixture.Seed.CreateVariantAsync(productId, $"AB-{token}");
        (Guid workflowId, Guid cutId) = await SeedWorkflowAsync(token);
        (Guid orderId, Guid eventId) = await SeedOrderAndEventAsync(token, workflowId, cutId, variantId);
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // The order has no retailer on record; the owner adds one by hand on the order page.
        await page.GotoAsync($"{_fixture.BaseUrl}/order-planning/faire/{orderId:D}");
        await Assertions.Expect(page.Locator("#order-retailer")).ToContainTextAsync("not recorded");
        await page.Locator("#order-retailer-edit").ClickAsync();
        await page.Locator("#order-retailer-name").FillAsync($"Harbor Home {token}");
        await page.Locator("#order-retailer-save").ClickAsync();
        await Assertions.Expect(page.Locator("#order-heading")).ToContainTextAsync($"Harbor Home {token}");
        await Assertions.Expect(page.Locator("#order-retailer")).ToContainTextAsync("entered by hand");

        // A stock batch is linked to the event from the Workshop details, without a production deadline.
        await page.GotoAsync($"{_fixture.BaseUrl}/workshop");
        await page.Locator("#queue-order").SelectOptionAsync(ProductionQueueStock);
        await page.Locator("#queue-search").FillAsync($"AB-{token}");
        await page.Locator("#production-queue tr.queue-row .queue-product").First.ClickAsync();
        await page.Locator("#batch-plan-edit").ClickAsync();
        await page.Locator("#batch-plan-event").SelectOptionAsync(eventId.ToString());
        await page.Locator("#batch-plan-target").FillAsync(string.Empty);
        await page.Locator("#batch-plan-form button[type=submit]").ClickAsync();
        await Assertions.Expect(page.Locator("#workshop-toast")).ToContainTextAsync("Batch event and deadline saved.");
        await Assertions.Expect(page.Locator("#details-order")).ToContainTextAsync($"Market {token}");

        // The dashboard shows the order with its retailer and the event's preparation with its date labeled.
        await page.GotoAsync($"{_fixture.BaseUrl}/");
        await Assertions.Expect(page.Locator("#stat-orders .dash-stat-label")).ToHaveTextAsync("Faire orders due this week");
        if (await page.Locator("#dash-deadlines-all").CountAsync() > 0)
        {
            await page.Locator("#dash-deadlines-all").ClickAsync();
        }

        ILocator order = page.Locator($"#deadline-order-{orderId:N}");
        await Assertions.Expect(order).ToContainTextAsync($"Harbor Home {token} · Faire order AO-{token}");
        ILocator preparation = page.Locator($"#deadline-event-{eventId:N}");
        await Assertions.Expect(preparation).ToContainTextAsync($"For Market {token}");
        await Assertions.Expect(preparation).ToContainTextAsync("Event date");
        Assert.Equal($"events/{eventId}", await preparation.Locator("a").First.GetAttributeAsync("href"));

        // Staff see the same deadline with its retailer, linked to its production rather than Owner-only order planning.
        await using IBrowserContext staffContext = await _fixture.NewContextAsync();
        IPage staffPage = await staffContext.NewPageAsync();
        string staffEmail = $"staff-{token}@penguinplank.test";
        await _fixture.Seed.CreateStaffAsync(staffEmail, BrowserApiFactory.OwnerPassword);
        await _fixture.SignInAsync(staffPage, staffEmail, BrowserApiFactory.OwnerPassword);
        await staffPage.GotoAsync($"{_fixture.BaseUrl}/");
        if (await staffPage.Locator("#dash-deadlines-all").CountAsync() > 0)
        {
            await staffPage.Locator("#dash-deadlines-all").ClickAsync();
        }

        ILocator staffOrder = staffPage.Locator($"#deadline-order-{orderId:N}");
        await Assertions.Expect(staffOrder).ToContainTextAsync($"Harbor Home {token}");
        string? href = await staffOrder.Locator("a").First.GetAttributeAsync("href");
        Assert.StartsWith("workshop?order=", href, StringComparison.Ordinal);
        await Assertions.Expect(staffPage.Locator("#stat-orders a, a#stat-orders")).ToHaveCountAsync(0);
        await staffPage.GotoAsync($"{_fixture.BaseUrl}/{href}");
        await Assertions.Expect(staffPage.Locator("#production-queue tr.queue-row")).ToHaveCountAsync(1);
    }

    private const string ProductionQueueStock = "stock";

    private PenguinPlankDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PenguinPlankDbContext>().UseSqlServer(_fixture.Api.ConnectionString).Options);

    private async Task<(Guid WorkflowId, Guid CutId)> SeedWorkflowAsync(string token)
    {
        await using PenguinPlankDbContext context = CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Accuracy flow {token}", ActiveFlag = true };
        var cut = new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Cut", SequenceOrder = 1 };
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(cut, new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Finish", SequenceOrder = 2 });
        await context.SaveChangesAsync();
        return (workflow.Id, cut.Id);
    }

    // Products and variants named to sort after everything else, each with one open batch, so production references records
    // beyond the first page of every list.
    private async Task<string> SeedManyAsync(string token, Guid workflowId, Guid cutId)
    {
        await using PenguinPlankDbContext context = CreateContext();
        DateTimeOffset target = LocalDateConverter.ToStoredValue(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30), s_zone);
        string last = string.Empty;
        for (int i = 0; i < ManyRecords; i++)
        {
            var product = new Product { Id = Guid.NewGuid(), Name = $"zz Many {token} {i:D3}", PublicationState = PublicationState.Draft, ActiveFlag = true };
            var variant = new ProductVariant { Id = Guid.NewGuid(), ProductId = product.Id, Sku = $"ZZ-{token}-{i:D3}", TrackingMode = TrackingMode.Quantity, UnitOfMeasure = "each", ActiveFlag = true };
            var batch = new ProductionBatch
            {
                Id = Guid.NewGuid(),
                ProductionWorkflowId = workflowId,
                VariantId = variant.Id,
                PlannedQuantity = 1,
                TargetDate = target,
                Status = BatchCreationPolicy.InitialBatchStatus,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };
            context.Products.Add(product);
            context.ProductVariants.Add(variant);
            context.ProductionBatches.Add(batch);
            context.ProductionBatchLines.Add(new ProductionBatchLine
            {
                Id = Guid.NewGuid(),
                ProductionBatchId = batch.Id,
                VariantId = variant.Id,
                PlannedQuantity = 1,
                CurrentStageId = cutId,
                Disposition = BatchCreationPolicy.InitialLineDisposition,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            last = product.Name;
        }

        await context.SaveChangesAsync();
        return last;
    }

    private async Task<(Guid OrderId, Guid EventId)> SeedOrderAndEventAsync(string token, Guid workflowId, Guid cutId, Guid variantId)
    {
        await using PenguinPlankDbContext context = CreateContext();
        DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, s_zone).DateTime);
        var order = new FaireOrder { Id = Guid.NewGuid(), OrderNumber = $"AO-{token}", OrderDate = today.AddDays(-3), ShipDate = today.AddDays(2) };
        context.FaireOrders.Add(order);
        context.FaireOrderLines.Add(new FaireOrderLine { Id = Guid.NewGuid(), FaireOrderId = order.Id, Position = 0, Description = "Board", Quantity = 2, UnitPrice = 10, VariantId = variantId });
        var market = new Event
        {
            Id = Guid.NewGuid(),
            Name = $"Market {token}",
            Timezone = LocalDateConverter.BusinessTimeZoneId,
            StartDate = DateTimeOffset.UtcNow.AddDays(12),
            EndDate = DateTimeOffset.UtcNow.AddDays(12).AddHours(6),
            Status = "Accepted",
        };
        context.Events.Add(market);
        var batch = new ProductionBatch
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflowId,
            VariantId = variantId,
            PlannedQuantity = 2,
            TargetDate = LocalDateConverter.ToStoredValue(today.AddDays(20), s_zone),
            Status = BatchCreationPolicy.InitialBatchStatus,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
        var orderBatch = new ProductionBatch
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflowId,
            VariantId = variantId,
            PlannedQuantity = 2,
            TargetDate = LocalDateConverter.ToStoredValue(today.AddDays(2), s_zone),
            Status = BatchCreationPolicy.InitialBatchStatus,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            SourceOrderChannel = "Faire",
            SourceOrderId = order.Id,
            SourceOrderNumber = order.OrderNumber,
        };
        context.ProductionBatches.AddRange(batch, orderBatch);
        foreach (ProductionBatch item in new[] { batch, orderBatch })
        {
            context.ProductionBatchLines.Add(new ProductionBatchLine
            {
                Id = Guid.NewGuid(),
                ProductionBatchId = item.Id,
                VariantId = variantId,
                PlannedQuantity = 2,
                CurrentStageId = cutId,
                Disposition = BatchCreationPolicy.InitialLineDisposition,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
        }

        await context.SaveChangesAsync();
        return (order.Id, market.Id);
    }
}
