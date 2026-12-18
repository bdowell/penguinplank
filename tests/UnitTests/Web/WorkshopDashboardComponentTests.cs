using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Dashboard;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Operations;
using PenguinPlank.Web.Pages;
using PenguinPlank.Web.Pages.Operations;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for the dashboard and workshop board (requirements B5 13.1 to 13.5, 13.9, 16.2, 16.5, 16.8, 16.9):
/// panels and links, stage grouping, wait display, button-driven advance, split, correction, completion and
/// creation, stale-edit refresh, retry key reuse, and Owner-only controls.
/// </summary>
public sealed class WorkshopDashboardComponentTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_workflowId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid s_cut = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid s_dry = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid s_batchId = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid s_readyLineId = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");
    private static readonly Guid s_waitingLineId = Guid.Parse("eeeeeeee-0000-0000-0000-000000000002");
    private static readonly Guid s_variantId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid s_eventId = Guid.Parse("99999999-0000-0000-0000-000000000001");
    private static readonly Guid s_productId = Guid.Parse("cccccccc-0000-0000-0000-0000000000aa");
    private static readonly Guid s_orderId = Guid.Parse("ffffffff-0000-0000-0000-000000000001");

    private readonly BunitContext _context = new();
    private readonly FakeProductionApi _production = new();
    private readonly FakeProductionAttachmentClient _attachments = new();
    private readonly FakeDashboardApi _dashboard = new();
    private readonly FakeTimeProvider _clock = new(s_now);
    private readonly FakeFaireApi _faire = new();
    private readonly FakeEventChoices _events = new();
    private readonly FakeCatalogApiClient _catalog = new();

    public WorkshopDashboardComponentTests()
    {
        _context.Services.AddSingleton<IProductionApiClient>(_production);
        _context.Services.AddSingleton<IProductionAttachmentApiClient>(_attachments);
        _context.Services.AddSingleton<IDashboardApiClient>(_dashboard);
        _context.Services.AddSingleton<IFaireOrderApiClient>(_faire);
        _context.Services.AddSingleton<IEventChoicesSource>(_events);
        _context.Services.AddSingleton<ICatalogApiClient>(_catalog);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
        _context.Services.AddSingleton<TimeProvider>(_clock);
        _context.Services.AddScoped<WorkshopBoardLoader>();
        _context.Services.AddScoped<ILineAdvanceService, LineAdvanceService>();
        _context.Services.AddScoped<BulkAdvanceRunner>();
    }

    public void Dispose() => _context.Dispose();

    // ---- Dashboard ----

    [Fact]
    public async Task Dashboard_Owner_ShowsFaireOrderSummaryRetailerDeadlinesActionsAndTheNextMarketAsync()
    {
        await SignInAsync("Owner");
        _dashboard.Result = ApiResult.Success(SampleDashboard());
        _production.Detail = SampleBatch() with { SourceOrder = new BatchSourceOrderContract { Channel = "Faire", OrderId = s_orderId, OrderNumber = "FA-9" } };
        _dashboard.OrderDeadlines = ApiResult.Success<IReadOnlyList<OrderDeadlineResponse>>(
        [
            new OrderDeadlineResponse(s_orderId, "Faire", "FA-9", "Cedar & Pine", new DateOnly(2026, 2, 27), 6),
            new OrderDeadlineResponse(Guid.NewGuid(), "Faire", "FA-10", null, new DateOnly(2026, 3, 3), 2),
        ]);

        IRenderedComponent<Home> page = _context.Render<Home>();

        Assert.Equal("Faire orders due this week", page.Find("#stat-orders .dash-stat-label").TextContent);
        Assert.Equal("1 order", page.Find("#stat-orders .dash-stat-value").TextContent);
        Assert.Equal("Ship by Feb 23â€“Mar 1", page.Find("#stat-orders .dash-stat-note").TextContent);
        Assert.Equal("order-planning?channel=Faire&shipFrom=2026-02-23&shipTo=2026-03-01", page.Find("#stat-orders").GetAttribute("href"));
        Assert.Equal("6 units", page.Find("#stat-units .dash-stat-value").TextContent);
        Assert.Equal("4 units", page.Find("#stat-ready .dash-stat-value").TextContent);
        Assert.Equal("workshop?show=ready", page.Find("#stat-ready").GetAttribute("href"));
        Assert.Equal("2 units", page.Find("#stat-waiting .dash-stat-value").TextContent);

        IReadOnlyList<IElement> deadlines = page.FindAll("#dash-deadlines li");
        Assert.Equal(2, deadlines.Count);
        Assert.Contains("Cedar & Pine Â· Faire order FA-9", deadlines[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("Overdue", deadlines[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("6 units in production", deadlines[0].TextContent, StringComparison.Ordinal);
        Assert.Equal($"order-planning/faire/{s_orderId:D}", deadlines[0].QuerySelector("a")!.GetAttribute("href"));
        Assert.Contains("Faire order FA-10", deadlines[1].TextContent, StringComparison.Ordinal);
        Assert.Contains("Retailer name not recorded", deadlines[1].TextContent, StringComparison.Ordinal);
        Assert.Contains("No production yet", deadlines[1].TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("market", page.Find("#dash-deadlines").TextContent, StringComparison.OrdinalIgnoreCase);

        IElement ready = page.Find($"#action-{s_readyLineId:N}");
        Assert.Contains("Advance to Dry", ready.TextContent, StringComparison.Ordinal);
        Assert.Equal($"workshop?show=ready&line={s_readyLineId:D}", ready.QuerySelector("a")!.GetAttribute("href"));
        Assert.Contains("Spring Market", page.Find("#dash-market-next").TextContent, StringComparison.Ordinal);
        Assert.Contains("Tentative", page.Find("#dash-market-following").TextContent, StringComparison.Ordinal);
        Assert.Equal(1, _dashboard.DashboardCalls);
    }

    [Fact]
    public async Task Dashboard_WithData_ShowsThreeEqualHeightSectionsInOneBalancedRowAsync()
    {
        await SignInAsync("Owner");
        _dashboard.Result = ApiResult.Success(SampleDashboard());

        IRenderedComponent<Home> page = _context.Render<Home>();

        foreach (string id in new[] { "#stat-orders", "#stat-units", "#stat-ready", "#stat-waiting" })
        {
            Assert.NotNull(page.Find(id));
        }

        IElement row = page.Find("#dash-deadlines").ParentElement!.ParentElement!;
        Assert.Contains("row", row.ClassList);
        Assert.Contains("g-3", row.ClassList);
        string[] sectionIds = ["dash-deadlines", "dash-actions", "dash-market"];
        string[] expectedColumns = ["col-12 col-md-6 col-xl-4", "col-12 col-md-6 col-xl-4", "col-12 col-xl-4"];
        Assert.Equal(sectionIds.Length, row.Children.Length);
        for (int index = 0; index < sectionIds.Length; index++)
        {
            IElement column = row.Children[index];
            Assert.Equal(expectedColumns[index], column.GetAttribute("class"));
            IElement section = Assert.Single(column.Children);
            Assert.Equal(sectionIds[index], section.Id);
            Assert.Contains("h-100", section.ClassList);
        }
    }

    [Fact]
    public async Task Dashboard_Staff_SeesOrderDeadlinesThatLinkToProductionNotOrderPlanningAsync()
    {
        await SignInAsync("Staff");
        _dashboard.Result = ApiResult.Success(SampleDashboard());
        _production.Detail = SampleBatch() with { SourceOrder = new BatchSourceOrderContract { Channel = "Faire", OrderId = s_orderId, OrderNumber = "FA-9" } };
        _dashboard.OrderDeadlines = ApiResult.Success<IReadOnlyList<OrderDeadlineResponse>>(
        [
            new OrderDeadlineResponse(s_orderId, "Faire", "FA-9", "Cedar & Pine", new DateOnly(2026, 2, 27), 6),
            new OrderDeadlineResponse(Guid.NewGuid(), "Faire", "FA-10", null, new DateOnly(2026, 3, 3), 2),
        ]);

        IRenderedComponent<Home> page = _context.Render<Home>();

        Assert.Equal("1 order", page.Find("#stat-orders .dash-stat-value").TextContent);
        Assert.Null(page.Find("#stat-orders").GetAttribute("href"));
        Assert.DoesNotContain(page.FindAll("#dash-deadlines a"), link => link.GetAttribute("href")!.StartsWith("order-planning", StringComparison.Ordinal));
        IReadOnlyList<IElement> deadlines = page.FindAll("#dash-deadlines li");
        Assert.Equal("workshop?order=Faire%20order%20FA-9", deadlines[0].QuerySelector("a")!.GetAttribute("href"));
        Assert.Empty(deadlines[1].QuerySelectorAll("a"));
        Assert.Equal(0, _faire.ListCalls);
    }

    [Fact]
    public async Task Dashboard_EventPreparation_ShowsTheEventDeadlineLabelAndLinksToTheEventAsync()
    {
        await SignInAsync("Owner");
        _dashboard.Result = ApiResult.Success(SampleDashboard());
        _production.Detail = SampleBatch() with
        {
            Event = new BatchEventContract { EventId = s_eventId, Name = "Spring Market", Date = new DateOnly(2026, 3, 4) },
            TargetDate = new DateOnly(2026, 3, 4),
            TargetDateFromEvent = true,
        };

        IRenderedComponent<Home> page = _context.Render<Home>();

        IElement entry = page.Find($"#deadline-event-{s_eventId:N}");
        Assert.Contains("For Spring Market", entry.TextContent, StringComparison.Ordinal);
        Assert.Contains("Event date", entry.TextContent, StringComparison.Ordinal);
        Assert.Equal($"events/{s_eventId}", entry.QuerySelector("a")!.GetAttribute("href"));
        Assert.Equal($"workshop?order={Uri.EscapeDataString(ProductionQueueBuilder.EventKey(s_eventId))}", entry.QuerySelector("a.dash-production-link")!.GetAttribute("href"));
    }

    [Fact]
    public async Task Dashboard_WaitEnds_ReadyCountAndActionUpdateWithoutAReloadAsync()
    {
        await SignInAsync("Owner");
        _dashboard.Result = ApiResult.Success(SampleDashboard());
        IRenderedComponent<Home> page = _context.Render<Home>();
        Assert.Equal("4 units", page.Find("#stat-ready .dash-stat-value").TextContent);

        _clock.Advance(TimeSpan.FromHours(2) + TimeSpan.FromMinutes(1));

        page.WaitForAssertion(() => Assert.Equal("0 units", page.Find("#stat-waiting .dash-stat-value").TextContent));
        Assert.Contains("Complete batch", page.Find($"#action-{s_waitingLineId:N}").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dashboard_OrdersFail_ShowsUnavailableAndAnIncompleteStateNotZeroAsync()
    {
        await SignInAsync("Owner");
        _dashboard.Result = ApiResult.Success(SampleDashboard());
        _dashboard.OrderDeadlines = ApiResult.Failure<IReadOnlyList<OrderDeadlineResponse>>(Error(ApiErrorKind.Connectivity));

        IRenderedComponent<Home> page = _context.Render<Home>();

        Assert.Equal("Unavailable", page.Find("#stat-orders .dash-stat-value").TextContent);
        Assert.Contains("Customer orders could not be refreshed", page.Find("#dash-stale").TextContent, StringComparison.Ordinal);
        Assert.Contains("Incomplete", page.Find("#dash-deadlines-incomplete").TextContent, StringComparison.Ordinal);
        Assert.Equal("6 units", page.Find("#stat-units .dash-stat-value").TextContent);
    }

    [Fact]
    public async Task Dashboard_MarketsFail_ShowsUnavailableAndRefreshRecoversAsync()
    {
        await SignInAsync("Owner");
        _dashboard.Result = ApiResult.Failure<DashboardResponse>(Error(ApiErrorKind.Connectivity));
        IRenderedComponent<Home> page = _context.Render<Home>();
        Assert.Contains("Markets could not be refreshed", page.Find("#dash-stale").TextContent, StringComparison.Ordinal);
        Assert.Contains("Markets are unavailable", page.Find("#dash-market").TextContent, StringComparison.Ordinal);

        _dashboard.Result = ApiResult.Success(SampleDashboard());
        page.Find("#dash-refresh").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("Spring Market", page.Find("#dash-market").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Empty(page.FindAll("#dash-stale"));
    }

    [Fact]
    public async Task Dashboard_MarketsRateLimited_ShowsTheStaleBannerWithTheRateLimitReasonAndRefreshRecoversAsync()
    {
        await SignInAsync("Owner");
        _dashboard.Result = ApiResult.Failure<DashboardResponse>(Error(ApiErrorKind.RateLimited));
        IRenderedComponent<Home> page = _context.Render<Home>();
        Assert.Contains("Markets could not be refreshed. Too many requests", page.Find("#dash-stale").TextContent, StringComparison.Ordinal);
        _dashboard.Result = ApiResult.Success(SampleDashboard());
        page.Find("#dash-refresh").Click();
        await page.WaitForAssertionAsync(() => Assert.Empty(page.FindAll("#dash-stale")), TimeSpan.FromSeconds(5));
    }
    [Fact]
    public async Task Dashboard_NoData_ShowsEmptyStatesAndZeroUnitsAsync()
    {
        await SignInAsync("Owner");
        _dashboard.Result = ApiResult.Success(SampleDashboard() with { NextEvents = [], Shortages = [], MissingEquipment = [], UnpackedConsumables = [] });
        _production.NoBatches = true;

        IRenderedComponent<Home> page = _context.Render<Home>();

        Assert.Equal("0 orders", page.Find("#stat-orders .dash-stat-value").TextContent);
        Assert.Equal("0 units", page.Find("#stat-units .dash-stat-value").TextContent);
        Assert.NotNull(page.Find("#dash-deadlines-empty"));
        Assert.NotNull(page.Find("#dash-actions-empty"));
        Assert.Contains("No markets are scheduled", page.Find("#dash-market").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Workshop_OwnerLinksAStockBatchToAnEventWithoutADeadlineAsync()
    {
        await SignInAsync("Owner");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        page.Find($"#queue-{s_readyLineId:N}").Click();

        page.Find("#batch-plan-edit").Click();
        page.Find("#batch-plan-event").Change(s_eventId.ToString());
        page.Find("#batch-plan-target").Change(string.Empty);
        page.Find("#batch-plan-form").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.PlanUpdates), TimeSpan.FromSeconds(5));
        (Guid batchId, UpdateBatchPlanContract request, string eTag) = _production.PlanUpdates[0];
        Assert.Equal((s_batchId, (Guid?)s_eventId, (DateOnly?)null, "etag-batch"), (batchId, request.EventId, request.TargetDate, eTag));
    }

    [Fact]
    public async Task Workshop_DashboardLinks_OpenTheQueueWithTheSameFilterAsync()
    {
        await SignInAsync("Staff");
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo($"workshop?show=waiting&line={s_waitingLineId:D}");

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        Assert.Equal("true", page.Find("#quick-waiting").GetAttribute("aria-pressed"));
        Assert.Equal($"queue-{s_waitingLineId:N}", Assert.Single(page.FindAll("#production-queue tr.queue-row")).Id);
        Assert.Contains("2 units", page.Find("#quick-waiting").TextContent, StringComparison.Ordinal);
        Assert.NotNull(page.Find("#production-details"));
    }

    [Fact]
    public async Task Workshop_StockOrderLink_ShowsOnlyStockWorkAsync()
    {
        await SignInAsync("Staff");
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo("workshop?order=stock");

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        Assert.Equal(ProductionQueueBuilder.StockOrderKey, page.Find("#queue-order").GetAttribute("value"));
        Assert.Equal(2, page.FindAll("#production-queue tr.queue-row").Count);
    }

    // ---- Workshop production queue ----

    [Fact]
    public async Task Workshop_Loaded_ShowsOneRowPerLineWithUnitsStageTargetAndNextActionAsync()
    {
        await SignInAsync("Staff");

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        Assert.Contains("6 units in production", page.Find("#production-total").TextContent, StringComparison.Ordinal);
        Assert.Contains("2 lines in 1 batch", page.Find("#production-total").TextContent, StringComparison.Ordinal);
        Assert.Equal(2, page.FindAll("#production-queue tr.queue-row").Count);
        IElement ready = page.Find($"#queue-{s_readyLineId:N}");
        Assert.Contains("Plank Board", ready.TextContent, StringComparison.Ordinal);
        Assert.Contains("SKU SKU-1", ready.TextContent, StringComparison.Ordinal);
        Assert.Contains("4 units", ready.TextContent, StringComparison.Ordinal);
        Assert.Contains("Cut", ready.TextContent, StringComparison.Ordinal);
        Assert.Contains("stage 1 of 2", ready.TextContent, StringComparison.Ordinal);
        Assert.Contains("Stock", ready.TextContent, StringComparison.Ordinal);
        Assert.Contains("Overdue", ready.TextContent, StringComparison.Ordinal);
        Assert.Equal("Advance to Dry", ready.QuerySelector("button[aria-label^='Advance']")!.TextContent.Trim());
        IElement waiting = page.Find($"#queue-{s_waitingLineId:N}");
        Assert.Contains("2 h 0 min left", waiting.TextContent, StringComparison.Ordinal);
        Assert.Null(waiting.QuerySelector("button[aria-label^='Advance']"));
        Assert.Empty(page.FindAll("#production-details"));
        Assert.DoesNotContain(page.FindAll("a, button"), element => element.TextContent.Contains("Manage workflows", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Workshop_QuickFilters_CountUnitsAndFollowTheWaitRuleAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        Assert.Contains("6 units", page.Find("#quick-all").TextContent, StringComparison.Ordinal);
        Assert.Contains("4 units", page.Find("#quick-readytoadvance").TextContent, StringComparison.Ordinal);
        Assert.Contains("2 units", page.Find("#quick-waiting").TextContent, StringComparison.Ordinal);
        page.Find("#quick-waiting").Click();

        IElement row = Assert.Single(page.FindAll("#production-queue tr.queue-row"));
        Assert.Equal($"queue-{s_waitingLineId:N}", row.Id);
        Assert.Contains("Showing 2 units of 6 units", page.Find("#queue-shown").TextContent, StringComparison.Ordinal);
        page.Find("#quick-readytoadvance").Click();
        Assert.Equal($"queue-{s_readyLineId:N}", Assert.Single(page.FindAll("#production-queue tr.queue-row")).Id);
    }

    [Fact]
    public async Task Workshop_SearchAndOrderFilter_NarrowTheQueueAndClearRestoresItAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        page.Find("#queue-search").Input("no such product");
        Assert.NotNull(page.Find("#queue-no-match"));
        page.Find("#queue-clear").Click();
        page.Find("#queue-order").Change(ProductionQueueBuilder.StockOrderKey);

        Assert.Equal(2, page.FindAll("#production-queue tr.queue-row").Count);
        page.Find("#queue-stage").Change("Dry");
        Assert.Equal($"queue-{s_waitingLineId:N}", Assert.Single(page.FindAll("#production-queue tr.queue-row")).Id);
    }

    [Fact]
    public async Task Workshop_Grouped_ShowsOccupiedStagesInSequenceWithUnitTotalsAndCollapsesAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        page.Find("#queue-grouped").Change(true);

        Assert.Equal(
            ["Plank Â· Cut Â· 4 units", "Plank Â· Dry Â· 2 units"],
            page.FindAll("tr.queue-group button").Select(button => button.TextContent.Replace("â–¾", string.Empty, StringComparison.Ordinal).Trim()));
        page.FindAll("tr.queue-group button")[0].Click();
        Assert.Equal($"queue-{s_waitingLineId:N}", Assert.Single(page.FindAll("#production-queue tr.queue-row")).Id);
        Assert.NotNull(page.Find($"#queue-{s_waitingLineId:N} .queue-action"));
    }

    [Fact]
    public async Task Workshop_WaitEnds_TheRowOffersTheAdvanceWithoutAReloadAsync()
    {
        await SignInAsync("Staff");
        _production.Detail = SampleBatch(waitingStage: s_cut);
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        Assert.Contains("1 h 0 min left", page.Find($"#queue-{s_readyLineId:N}").TextContent, StringComparison.Ordinal);

        _clock.Advance(TimeSpan.FromMinutes(61));

        page.WaitForAssertion(() => Assert.NotNull(page.Find($"#queue-{s_readyLineId:N} button[aria-label='Advance SKU-1 Plank to Dry']")));
        Assert.Equal(1, _production.BatchListCalls);
        Assert.Contains("4 units", page.Find("#quick-readytoadvance").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Workshop_Staff_HidesOwnerControlsAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        page.Find($"#queue-{s_readyLineId:N}").Click();

        Assert.NotNull(page.Find("#production-details"));
        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Contains("Correct stage", StringComparison.Ordinal));
        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Trim() is "Cancel batch" or "Delete batch");
        Assert.Empty(page.FindAll("#new-batch"));
    }

    [Fact]
    public async Task Workshop_Details_ShowBatchOrderAndTheFullWorkflowAndCloseKeepsFiltersAsync()
    {
        await SignInAsync("Owner");
        _production.Detail = SampleBatch() with { SourceOrder = new BatchSourceOrderContract { Channel = "Faire", OrderId = s_orderId, OrderNumber = "FA-9" } };
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        page.Find("#queue-search").Input("Plank");

        page.Find($"#queue-{s_readyLineId:N} .queue-product").Click();

        IElement panel = page.Find("#production-details");
        Assert.Equal("Plank Board", panel.QuerySelector("h2")!.TextContent);
        Assert.Equal($"order-planning/faire/{s_orderId:D}", page.Find("#details-order a").GetAttribute("href"));
        Assert.Equal(["Cut Â· this line", "Dry"], page.FindAll("#details-stages li span.me-auto").Select(item => item.TextContent.Trim()));
        Assert.Contains("FA-9", page.Find($"#queue-{s_readyLineId:N}").TextContent, StringComparison.Ordinal);
        Assert.Contains(page.FindAll("#production-details button"), b => b.TextContent.Contains("Correct stage", StringComparison.Ordinal));
        page.Find("#production-details-close").Click();

        Assert.Empty(page.FindAll("#production-details"));
        Assert.Equal("Plank", page.Find("#queue-search").GetAttribute("value"));
    }

    [Fact]
    public async Task Workshop_DashboardBatchLink_OpensItsDetailsAsync()
    {
        await SignInAsync("Staff");

        _context.Services.GetRequiredService<NavigationManager>().NavigateTo($"workshop?batch={s_batchId:D}");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        Assert.NotNull(page.Find("#production-details"));
    }

    [Fact]
    public async Task Workshop_Advance_SendsNextStageWithETagAndKeyReloadsAndDoesNotOpenDetailsAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.TransitionResults.Enqueue(ApiResult.Success(new LineProgressResponse { LineId = s_readyLineId, CurrentStageId = s_dry, ETag = "new" }));

        page.Find("button[aria-label='Advance SKU-1 Plank to Dry']").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("Advanced 4 units of Plank Board to Dry.", page.Find("#workshop-toast").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        TransitionCall call = Assert.Single(_production.Transitions);
        Assert.Equal(s_readyLineId, call.LineId);
        Assert.Equal(s_dry, call.Request.TargetStageId);
        Assert.Equal("etag-ready", call.ETag);
        Assert.Equal("key-1", call.Key);
        Assert.Equal(2, _production.BatchListCalls);
        Assert.Empty(page.FindAll("#production-details"));
    }

    [Fact]
    public async Task Loader_VariantWithWoodComposition_CarriesItOnProductInfoAsync()
    {
        Guid cherry = Guid.NewGuid();
        _catalog.VariantWood = [new WoodComponentContract { WoodSpeciesId = cherry, Proportion = 60m }];
        WorkshopBoardLoader loader = _context.Services.GetRequiredService<WorkshopBoardLoader>();

        ApiResult<WorkshopBoardData> result = await loader.LoadAsync();

        Assert.True(result.IsSuccess);
        ProductInfo info = result.Value!.Products![s_variantId];
        WoodComponentContract component = Assert.Single(info.Wood);
        Assert.Equal((cherry, 60m), (component.WoodSpeciesId, component.Proportion));
    }

    [Fact]
    public async Task Workshop_Reload_ReadsTheWoodLookupOnlyOnceAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.TransitionResults.Enqueue(ApiResult.Success(new LineProgressResponse { LineId = s_readyLineId, CurrentStageId = s_dry, ETag = "new" }));

        page.Find("button[aria-label='Advance SKU-1 Plank to Dry']").Click();

        await page.WaitForAssertionAsync(() => Assert.Equal(2, _production.BatchListCalls), TimeSpan.FromSeconds(5));
        Assert.Equal(1, _catalog.WoodCalls);
        Assert.Empty(page.FindAll("#wood-lookup-retry"));
    }

    [Fact]
    public async Task Workshop_WoodLookupFails_ShowsNoticeAndStillShowsTheQueueAsync()
    {
        await SignInAsync("Staff");
        _catalog.WoodResults.Enqueue(ApiResult.Failure<IReadOnlyList<WoodSpeciesNameResponse>>(Error(ApiErrorKind.Connectivity)));

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        await page.WaitForAssertionAsync(() => Assert.Contains("Wood badges are unavailable right now.", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.NotNull(page.Find($"#queue-{s_readyLineId:N}"));
        Assert.Contains("6 units in production", page.Find("#production-total").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Workshop_WoodLookupTryAgain_ReadsOnlyTheLookupAndClearsTheNoticeAsync()
    {
        await SignInAsync("Staff");
        _catalog.WoodResults.Enqueue(ApiResult.Failure<IReadOnlyList<WoodSpeciesNameResponse>>(Error(ApiErrorKind.Connectivity)));
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        await page.WaitForAssertionAsync(() => Assert.NotNull(page.Find("#wood-lookup-retry")), TimeSpan.FromSeconds(5));

        page.Find("#wood-lookup-retry").Click();

        await page.WaitForAssertionAsync(() => Assert.Empty(page.FindAll("#wood-lookup-retry")), TimeSpan.FromSeconds(5));
        Assert.Equal(2, _catalog.WoodCalls);
        Assert.Equal(1, _production.BatchListCalls);
        Assert.DoesNotContain("Wood badges are unavailable", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Workshop_RowWithRecordedWood_ShowsBadgesNextToTheVariantAndAStageProgressIndicatorAsync()
    {
        await SignInAsync("Staff");
        Guid cherry = Guid.NewGuid();
        _catalog.VariantWood = [new WoodComponentContract { WoodSpeciesId = cherry, Proportion = 100m }];
        _catalog.WoodResults.Enqueue(ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>([new WoodSpeciesNameResponse { Id = cherry, Name = "Cherry", IsArchived = false }]));

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        await page.WaitForAssertionAsync(() => Assert.Equal("Cherry", Assert.Single(page.Find($"#queue-{s_readyLineId:N}").QuerySelectorAll(".wood-badge.wood-cherry")).TextContent), TimeSpan.FromSeconds(5));
        IElement row = page.Find($"#queue-{s_readyLineId:N}");
        Assert.Equal("stage 1 of 2", row.QuerySelector(".stage-progress-text")!.TextContent);
        Assert.Equal(2, row.QuerySelectorAll(".stage-progress-segment").Length);
        Assert.DoesNotContain("cost", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Workshop_RowWithNoRecordedWood_ShowsNoBadgesAsync()
    {
        await SignInAsync("Staff");

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        Assert.Empty(page.FindAll(".wood-badge"));
        Assert.NotNull(page.Find($"#queue-{s_readyLineId:N} .stage-progress"));
    }

    [Fact]
    public async Task Workshop_NoRecordedWoodAndSpeciesInName_ShowsTheNameDerivedBadgeInTableAndBoardAsync()
    {
        await SignInAsync("Staff");
        _catalog.VariantName = "Small / Cherry";

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        await page.WaitForAssertionAsync(() => Assert.Equal("Cherry", Assert.Single(page.Find($"#queue-{s_readyLineId:N}").QuerySelectorAll(".wood-badge.wood-cherry")).TextContent), TimeSpan.FromSeconds(5));
        page.Find("#view-board").Click();
        Assert.Equal("Cherry", Assert.Single(page.Find($"#card-{s_readyLineId:N}").QuerySelectorAll(".wood-badge.wood-cherry")).TextContent);
    }

    [Fact]
    public async Task Workshop_RecordedWoodAndSpeciesInName_ShowsOnlyTheCompositionBadgesAsync()
    {
        await SignInAsync("Staff");
        Guid walnut = Guid.NewGuid();
        _catalog.VariantName = "Small / Cherry";
        _catalog.VariantWood = [new WoodComponentContract { WoodSpeciesId = walnut, Proportion = 100m }];
        _catalog.WoodResults.Enqueue(ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>([new WoodSpeciesNameResponse { Id = walnut, Name = "Walnut", IsArchived = false }]));

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        await page.WaitForAssertionAsync(() => Assert.Equal("Walnut", Assert.Single(page.Find($"#queue-{s_readyLineId:N}").QuerySelectorAll(".wood-badge")).TextContent), TimeSpan.FromSeconds(5));
        Assert.Empty(page.FindAll(".wood-cherry"));
    }

    [Fact]
    public async Task Workshop_LookupFailsButNameHasSpeciesWord_ShowsTheBadgeAndTheNoticeAsync()
    {
        await SignInAsync("Staff");
        _catalog.VariantName = "Small / Cherry";
        _catalog.WoodResults.Enqueue(ApiResult.Failure<IReadOnlyList<WoodSpeciesNameResponse>>(Error(ApiErrorKind.Connectivity)));

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        await page.WaitForAssertionAsync(() => Assert.Contains("Wood badges are unavailable right now.", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Single(page.Find($"#queue-{s_readyLineId:N}").QuerySelectorAll(".wood-badge.wood-cherry"));
    }

    [Fact]
    public async Task Workshop_WoodLookupFails_ShowsNoBadgesButKeepsTheProgressIndicatorAsync()
    {
        await SignInAsync("Staff");
        _catalog.VariantWood = [new WoodComponentContract { WoodSpeciesId = Guid.NewGuid(), Proportion = 100m }];
        _catalog.WoodResults.Enqueue(ApiResult.Failure<IReadOnlyList<WoodSpeciesNameResponse>>(Error(ApiErrorKind.Connectivity)));

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        await page.WaitForAssertionAsync(() => Assert.Contains("Wood badges are unavailable right now.", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Empty(page.FindAll(".wood-badge"));
        Assert.Equal("stage 1 of 2", page.Find($"#queue-{s_readyLineId:N} .stage-progress-text").TextContent);
    }

    [Fact]
    public async Task Workshop_AdvanceStale_ShowsRefreshPromptAndRefreshReloadsWithoutOverwritingAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.TransitionResults.Enqueue(ApiResult.Failure<LineProgressResponse>(Error(ApiErrorKind.StaleVersion)));

        page.Find("button[aria-label='Advance SKU-1 Plank to Dry']").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("changed by someone else", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Single(_production.Transitions);
        FindButton(page, "Refresh queue").Click();
        await page.WaitForAssertionAsync(() => Assert.Equal(2, _production.BatchListCalls), TimeSpan.FromSeconds(5));
        Assert.Single(_production.Transitions);
    }

    [Fact]
    public async Task Workshop_AdvanceConnectivityLoss_RetryReusesSameKeyAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.TransitionResults.Enqueue(ApiResult.Failure<LineProgressResponse>(Error(ApiErrorKind.Connectivity)));
        _production.TransitionResults.Enqueue(ApiResult.Success(new LineProgressResponse { LineId = s_readyLineId, CurrentStageId = s_dry, ETag = "new" }));

        page.Find("button[aria-label='Advance SKU-1 Plank to Dry']").Click();
        await page.WaitForAssertionAsync(() => Assert.Contains("nothing is queued", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        FindButton(page, "Try again").Click();

        await page.WaitForAssertionAsync(() => Assert.Equal(2, _production.Transitions.Count), TimeSpan.FromSeconds(5));
        Assert.Equal(["key-1", "key-1"], _production.Transitions.Select(call => call.Key));
    }

    [Fact]
    public async Task Workshop_OwnerOverrideDuringWait_RequiresReasonThenSendsOverrideAsync()
    {
        await SignInAsync("Owner");
        _production.Detail = SampleBatch(waitingStage: s_cut);
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.TransitionResults.Enqueue(ApiResult.Success(new LineProgressResponse { LineId = s_readyLineId, CurrentStageId = s_dry, ETag = "new" }));
        string id = $"line-{s_readyLineId:N}-panel";

        page.Find("button[aria-label='Override the wait for SKU-1 Plank']").Click();
        FindButton(page, "Override wait and advance to Dry").Click();
        page.Find("form[aria-label='Advance with wait override']").Submit();
        Assert.Contains("reason for overriding the wait period", page.Markup, StringComparison.Ordinal);
        Assert.Empty(_production.Transitions);

        page.Find($"#{id}-override").Input("Wood is dry early");
        page.Find("form[aria-label='Advance with wait override']").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Transitions), TimeSpan.FromSeconds(5));
        Assert.Equal("Wood is dry early", _production.Transitions[0].Request.WaitOverrideReason);
    }

    [Fact]
    public async Task Workshop_Split_InvalidTotalSendsNothingAndValidTotalSendsQuantitiesAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.SplitResults.Enqueue(ApiResult.Success(new SplitLineResponse { ParentLineId = s_readyLineId, ParentETag = "p" }));
        string id = $"line-{s_readyLineId:N}-panel";
        page.Find($"#queue-{s_readyLineId:N}").Click();

        page.Find("button[aria-label='Split SKU-1 Plank into sublots']").Click();
        page.Find($"#{id}-split").Input("1,1");
        page.Find("form[aria-label='Split into sublots']").Submit();
        Assert.Contains("add up to", page.Markup, StringComparison.Ordinal);
        Assert.Empty(_production.Splits);

        page.Find($"#{id}-split").Input("3,1");
        page.Find("form[aria-label='Split into sublots']").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Splits), TimeSpan.FromSeconds(5));
        Assert.Equal([3, 1], _production.Splits[0].Request.Quantities!.Select(q => q!.Value));
        await page.WaitForAssertionAsync(() => Assert.Contains("Split Plank Board into 2 sublots", page.Find("#workshop-toast").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Workshop_OwnerCorrection_SendsTargetStageAndReasonAsync()
    {
        await SignInAsync("Owner");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.CorrectionResults.Enqueue(ApiResult.Success(new LineProgressResponse { LineId = s_readyLineId, CurrentStageId = s_dry, ETag = "new" }));
        string id = $"line-{s_readyLineId:N}-panel";
        page.Find($"#queue-{s_readyLineId:N}").Click();

        page.Find("button[aria-label='Correct the stage of SKU-1 Plank']").Click();
        page.Find($"#{id}-target").Change(s_dry.ToString());
        page.Find($"#{id}-reason").Input("Entered wrong stage");
        page.Find("form[aria-label='Correct stage']").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Corrections), TimeSpan.FromSeconds(5));
        Assert.Equal(s_dry, _production.Corrections[0].Request.TargetStageId);
        Assert.Equal("Entered wrong stage", _production.Corrections[0].Request.Reason);
    }

    [Fact]
    public async Task Workshop_CompleteBatch_CoversLinesHiddenByFiltersAndExplainsStockAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.CompleteResults.Enqueue(ApiResult.Success(new CompleteBatchResponse { BatchId = s_batchId, Status = "Completed", AcceptedQuantity = 6 }));
        string panel = $"complete-{s_batchId:N}";
        page.Find("#quick-waiting").Click();
        page.Find($"#queue-{s_waitingLineId:N}").Click();

        Assert.Contains("Accepted units are added to finished stock", page.Find("#details-completion").TextContent, StringComparison.Ordinal);
        Assert.Contains("2 of 6 units are at the last stage", page.Find("#details-completion-readiness").TextContent, StringComparison.Ordinal);
        page.Find("button[aria-controls='" + panel + "']").Click();
        page.Find($"#{panel}").Submit();
        Assert.Contains(page.FindAll("div[role='alert']"), alert => alert.TextContent.Contains("Fix these before completing", StringComparison.Ordinal));
        Assert.Empty(_production.Completions);

        page.Find($"#{panel}-{s_readyLineId:N}-accepted").Input("4");
        page.Find($"#{panel}-{s_waitingLineId:N}-accepted").Input("2");
        page.Find($"#{panel}").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Completions), TimeSpan.FromSeconds(5));
        Assert.Equal([4, 2], _production.Completions[0].Request.Lines!.Select(line => line!.Accepted!.Value));
        await page.WaitForAssertionAsync(() => Assert.Contains("Batch completed", page.Find("#workshop-toast").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Workshop_OwnerNewBatch_OpensTheFormFromTheHeaderAndSendsContractAsync()
    {
        await SignInAsync("Owner");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.CreateResults.Enqueue(ApiResult.Success(new CreatedResource { Id = Guid.NewGuid() }));

        page.Find("#new-batch").Click();
        page.Find("#batch-workflow").Change(s_workflowId.ToString());
        page.Find("#batch-line-1-variant").Change(s_variantId.ToString());
        page.Find("#batch-target").Change("2026-04-02");
        page.Find("#batch-line-1-quantity").Input("8");
        page.Find("#batch-create-form").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Creations), TimeSpan.FromSeconds(5));
        Assert.Equal(s_workflowId, _production.Creations[0].Request.WorkflowId);
        Assert.Equal(8, _production.Creations[0].Request.Lines![0]!.Quantity);
        await page.WaitForAssertionAsync(() => Assert.Contains("Batch created.", page.Find("#workshop-toast").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Empty(page.FindAll("#batch-create-form"));
    }

    [Fact]
    public async Task Workshop_OwnerCancel_RequiresReasonThenSendsItWithTheBatchETagAsync()
    {
        await SignInAsync("Owner");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        page.Find($"#queue-{s_readyLineId:N}").Click();

        FindButton(page, "Cancel batch").Click();
        page.Find("form[aria-label='Cancel batch']").Submit();
        Assert.Empty(_production.Cancellations);
        Assert.Contains("Enter a reason", page.Markup, StringComparison.Ordinal);

        page.Find($"#cancel-reason-{s_batchId:N}").Input("Customer order canceled");
        page.Find("form[aria-label='Cancel batch']").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Cancellations), TimeSpan.FromSeconds(5));
        Assert.Equal((s_batchId, "Customer order canceled", "etag-batch"), _production.Cancellations[0]);
        await page.WaitForAssertionAsync(() => Assert.Contains("Batch canceled.", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Workshop_OwnerDelete_IsOfferedOnlyWhenAllowedAndAsksForConfirmationAsync()
    {
        await SignInAsync("Owner");
        IRenderedComponent<WorkshopBoard> withProgress = _context.Render<WorkshopBoard>();
        withProgress.Find($"#queue-{s_readyLineId:N}").Click();
        Assert.DoesNotContain(withProgress.FindAll("button"), b => b.TextContent.Trim() == "Delete batch");

        _production.Detail = SampleBatch() with { CanDelete = true };
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        page.Find($"#queue-{s_readyLineId:N}").Click();
        FindButton(page, "Delete batch").Click();
        Assert.Empty(_production.Deletions);
        FindButton(page, "Yes, delete permanently").Click();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Deletions), TimeSpan.FromSeconds(5));
        Assert.Equal((s_batchId, "etag-batch"), _production.Deletions[0]);
    }

    [Fact]
    public async Task Workshop_OwnerDeleteStale_ShowsRefreshPromptAsync()
    {
        await SignInAsync("Owner");
        _production.Detail = SampleBatch() with { CanDelete = true };
        _production.RemovalResults.Enqueue(ApiResult.Failure(Error(ApiErrorKind.StaleVersion)));
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        page.Find($"#queue-{s_readyLineId:N}").Click();

        FindButton(page, "Delete batch").Click();
        FindButton(page, "Yes, delete permanently").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("changed since the board was loaded", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    // ---- helpers ----

    private static ApiError Error(ApiErrorKind kind) => new(kind, StatusCode: null, ErrorCode: null, "t", Detail: null, CorrelationId: null);

    private static IElement FindButton<TComponent>(IRenderedComponent<TComponent> page, string text)
        where TComponent : IComponent =>
        page.FindAll("button").First(button => button.TextContent.Trim() == text);

    private async Task SignInAsync(string role)
    {
        var session = new AuthSession(new FakeAuthApiClient(role));
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);
    }

    private static DashboardResponse SampleDashboard() => new()
    {
        GeneratedAtUtc = s_now,
        BusinessTimeZone = "America/Los_Angeles",
        BusinessToday = new DateOnly(2026, 3, 1),
        NextEvents =
        [
            new DashboardEventResponse { EventId = s_eventId, Name = "Spring Market", Venue = "Town Hall", Timezone = "UTC", StartInstant = s_now.AddDays(3), EndInstant = s_now.AddDays(3).AddHours(6), Status = "Accepted", Link = "/api/v1/events/x" },
            new DashboardEventResponse { EventId = Guid.NewGuid(), Name = "Winter Fair", Timezone = "UTC", StartInstant = s_now.AddDays(10), Status = "Applied", Link = "/api/v1/events/y" },
        ],
        ProductionDeadlines =
        [
            new DashboardBatchResponse { BatchId = s_batchId, Priority = 1, TargetDate = new DateOnly(2026, 2, 20), PlannedQuantity = 6, RemainingQuantity = 6, IsOverdue = true, IsDueBeforeNextEvent = true, Link = "/api/v1/production-batches/x" },
        ],
        BlockedStages =
        [
            new DashboardBlockedStageResponse { BatchId = s_batchId, LineId = s_waitingLineId, StageName = "Cut", RemainingQuantity = 2, WaitUntilUtc = s_now.AddHours(2), NextStageName = "Dry", NextAction = "Advance to Dry when the wait ends.", Link = "/api/v1/production-batches/x" },
        ],
        Shortages =
        [
            new DashboardShortageResponse { EventId = s_eventId, EventName = "Spring Market", PackingItemId = Guid.NewGuid(), Label = "Plank", PlannedQuantity = 5, PackedQuantity = 0, ShortageQuantity = 3, Link = "/api/v1/events/x/packing-items" },
        ],
        MissingEquipment =
        [
            new DashboardPackingItemResponse { EventId = s_eventId, EventName = "Spring Market", PackingItemId = Guid.NewGuid(), Label = "Tent", PlannedQuantity = 1, Link = "/api/v1/events/x/packing-items" },
        ],
        UnpackedConsumables =
        [
            new DashboardPackingItemResponse { EventId = s_eventId, EventName = "Spring Market", PackingItemId = Guid.NewGuid(), Label = "Oil", PlannedQuantity = 2, Link = "/api/v1/events/x/packing-items" },
        ],
    };

    private static ProductionBatchDetailResponse SampleBatch(Guid? waitingStage = null) => new()
    {
        BatchId = s_batchId,
        WorkflowId = s_workflowId,
        Status = "Planned",
        Priority = 1,
        TargetDate = new DateOnly(2026, 2, 20),
        PlannedQuantity = 6,
        ETag = "etag-batch",
        Lines =
        [
            new ProductionBatchLineResponse
            {
                LineId = s_readyLineId,
                VariantId = s_variantId,
                PlannedQuantity = 4,
                CurrentStageId = s_cut,
                WaitUntilUtc = waitingStage == s_cut ? s_now.AddHours(1) : null,
                ETag = "etag-ready",
            },
            new ProductionBatchLineResponse
            {
                LineId = s_waitingLineId,
                VariantId = s_variantId,
                PlannedQuantity = 2,
                CurrentStageId = s_dry,
                WaitUntilUtc = s_now.AddHours(2),
                ETag = "etag-waiting",
            },
        ],
    };

    private static FaireOrderResponse FaireOrder(Guid id, string number, DateOnly ship) =>
        new(id, number, ship.AddDays(-14), ship, [new FaireOrderLineResponse(Guid.NewGuid(), "SKU-1", "Plank", 6, 20m, s_variantId, "SKU-1 Plank", "l")], "e");

    private sealed class FakeEventChoices : IEventChoicesSource
    {
        public IReadOnlyList<EventChoice> Choices { get; set; } = [new EventChoice(s_eventId, "Spring Market", new DateOnly(2026, 3, 4), "Accepted")];

        public Task<ApiResult<IReadOnlyList<EventChoice>>> ListAsync(DateOnly today, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(Choices));
    }

    private sealed class FakeFaireApi : IFaireOrderApiClient
    {
        public IReadOnlyList<FaireOrderResponse> Orders { get; set; } = [];

        public int ListCalls { get; private set; }

        public Task<ApiResult<IReadOnlyList<FaireOrderResponse>>> ListAsync()
        {
            ListCalls++;
            return Task.FromResult(ApiResult.Success(Orders));
        }

        public Task<ApiResult<FaireImportResponse>> ImportAsync(byte[] pdf, string key, bool replaceRetailerName = false) => throw new NotSupportedException();

        public Task<ApiResult> SetRetailerNameAsync(Guid orderId, string? retailerName, string eTag) => throw new NotSupportedException();

        public Task<ApiResult> MapAsync(Guid lineId, Guid variantId, string eTag) => throw new NotSupportedException();

        public Task<ApiResult> VerifyMatchAsync(Guid lineId, string eTag) => throw new NotSupportedException();

        public Task<ApiResult> LinkShopifyOrderAsync(Guid orderId, string? shopifyOrderReference, string eTag) => throw new NotSupportedException();

        public Task<ApiResult> SetShippedAsync(Guid orderId, bool shipped, string eTag) => throw new NotSupportedException();

        public Task<ApiResult<FaireOrderRefreshResponse>> RefreshAsync()
        {
            throw new NotImplementedException();
        }

        public Task<ApiResult<FaireOrderSyncStatusResponse>> GetSyncStatusAsync()
        {
            throw new NotImplementedException();
        }

        public Task<ApiResult<OrderRemovalInfoResponse>> GetRemovalInfoAsync(Guid orderId)
        {
            throw new NotSupportedException();
        }

        public Task<ApiResult> RemoveOrderAsync(Guid orderId, string etag, bool exclude)
        {
            throw new NotSupportedException();
        }

        public Task<ApiResult> ExcludeOrderAsync(Guid orderId, string etag, string? reason, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<ApiResult> RestoreOrderAsync(Guid orderId, string etag, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }

    // ---- fakes ----

    private sealed record TransitionCall(Guid LineId, StageTransitionContract Request, string ETag, string? Key);

    private sealed record CorrectionCall(Guid LineId, StageCorrectionContract Request, string ETag, string? Key);

    private sealed record SplitCall(Guid LineId, SplitLineContract Request, string ETag, string? Key);

    private sealed record CompleteCall(Guid BatchId, CompleteBatchContract Request, string? Key);

    private sealed record CreateCall(CreateBatchContract Request, string? Key);

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed class FakeAuthApiClient(string role) : IAuthApiClient
    {
        public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "a@b.test", Role = role }));
    }

    private sealed class FakeDashboardApi : IDashboardApiClient
    {
        public ApiResult<DashboardResponse> Result { get; set; } = ApiResult.Success(new DashboardResponse
        {
            GeneratedAtUtc = s_now,
            NextEvents = [],
            ProductionDeadlines =
            [
                new DashboardBatchResponse { BatchId = s_batchId, Priority = 1, PlannedQuantity = 6, RemainingQuantity = 6, IsOverdue = true, IsDueBeforeNextEvent = false, Link = "x" },
            ],
            BlockedStages = [],
            Shortages = [],
            MissingEquipment = [],
            UnpackedConsumables = [],
        });

        public Task<ApiResult<DashboardResponse>> GetDashboardAsync(CancellationToken cancellationToken = default)
        {
            DashboardCalls++;
            return Task.FromResult(Result);
        }

        public int DashboardCalls { get; private set; }

        public ApiResult<IReadOnlyList<OrderDeadlineResponse>> OrderDeadlines { get; set; } = ApiResult.Success<IReadOnlyList<OrderDeadlineResponse>>([]);

        public Task<ApiResult<IReadOnlyList<OrderDeadlineResponse>>> ListOrderDeadlinesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OrderDeadlines);

        public Task<ApiResult<PagedResponse<SearchResultResponse>>> SearchAsync(string text, PagingOptions? paging = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeCatalogApiClient : ICatalogApiClient
    {
        public IReadOnlyList<WoodComponentContract> VariantWood { get; set; } = [];

        public string? VariantName { get; set; } = "Plank";

        public Queue<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> WoodResults { get; } = new();

        public int WoodCalls { get; private set; }

        public Task<ApiResult<PagedResponse<VariantResponse>>> ListVariantsAsync(VariantListQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<VariantResponse>
            {
                Items =
                [
                    new VariantResponse
                    {
                        VariantId = s_variantId,
                        ProductId = s_productId,
                        Sku = "SKU-1",
                        Name = VariantName,
                        TrackingMode = "Quantity",
                        UnitOfMeasure = "each",
                        Currency = "USD",
                        IsActive = true,
                        ETag = "v",
                        WoodComposition = VariantWood,
                    },
                ],
                TotalCount = 1,
                PageNumber = 1,
                PageSize = 200,
            }));

        public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<ProductResponse>
            {
                Items =
                [
                    new ProductResponse
                    {
                        ProductId = s_productId,
                        Name = "Plank Board",
                        PublicationState = "Draft",
                        IsActive = true,
                        ETag = "p",
                        CreatedAt = s_now,
                        UpdatedAt = s_now,
                    },
                ],
                TotalCount = 1,
                PageNumber = 1,
                PageSize = 200,
            }));

        public Task<ApiResult<ProductResponse>> GetProductAsync(Guid productId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateProductAsync(CreateProductContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> UpdateProductAsync(Guid productId, UpdateProductContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<VariantResponse>> GetVariantAsync(Guid variantId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateVariantAsync(CreateVariantContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> UpdateVariantAsync(Guid variantId, UpdateVariantContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<PagedResponse<PieceResponse>>> ListPiecesAsync(PieceListQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<PieceResponse>> GetPieceAsync(Guid pieceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreatePieceAsync(CreatePieceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> ListWoodSpeciesAsync(CancellationToken cancellationToken = default)
        {
            WoodCalls++;
            return Task.FromResult(WoodResults.Count > 0 ? WoodResults.Dequeue() : ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>([]));
        }


        public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeProductionApi : IProductionApiClient
    {
        public ProductionBatchDetailResponse Detail { get; set; } = SampleBatch();

        public int BatchListCalls { get; private set; }

        public bool NoBatches { get; set; }

        public Queue<ApiResult<LineProgressResponse>> TransitionResults { get; } = new();

        public Queue<ApiResult<LineProgressResponse>> CorrectionResults { get; } = new();

        public Queue<ApiResult<SplitLineResponse>> SplitResults { get; } = new();

        public Queue<ApiResult<CompleteBatchResponse>> CompleteResults { get; } = new();

        public Queue<ApiResult<CreatedResource>> CreateResults { get; } = new();

        public List<TransitionCall> Transitions { get; } = [];

        public List<CorrectionCall> Corrections { get; } = [];

        public List<SplitCall> Splits { get; } = [];

        public List<CompleteCall> Completions { get; } = [];

        public List<CreateCall> Creations { get; } = [];

        public List<(Guid BatchId, string? Reason, string ETag)> Cancellations { get; } = [];

        public List<(Guid BatchId, string ETag)> Deletions { get; } = [];

        public Queue<ApiResult> RemovalResults { get; } = new();

        public Task<ApiResult> CancelBatchAsync(Guid batchId, CancelBatchContract request, string eTag, CancellationToken cancellationToken = default)
        {
            Cancellations.Add((batchId, request.Reason, eTag));
            return Task.FromResult(RemovalResults.Count > 0 ? RemovalResults.Dequeue() : ApiResult.Success());
        }

        public List<(Guid BatchId, UpdateBatchPlanContract Request, string ETag)> PlanUpdates { get; } = [];

        public Task<ApiResult> UpdateBatchPlanAsync(Guid batchId, UpdateBatchPlanContract request, string eTag, CancellationToken cancellationToken = default)
        {
            PlanUpdates.Add((batchId, request, eTag));
            return Task.FromResult(ApiResult.Success());
        }

        public Task<ApiResult> DeleteBatchAsync(Guid batchId, string eTag, CancellationToken cancellationToken = default)
        {
            Deletions.Add((batchId, eTag));
            return Task.FromResult(RemovalResults.Count > 0 ? RemovalResults.Dequeue() : ApiResult.Success());
        }

        public Task<ApiResult<PagedResponse<WorkflowResponse>>> ListWorkflowsAsync(bool includeInactive = false, PagingOptions? paging = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<WorkflowResponse>
            {
                Items =
                [
                    new WorkflowResponse
                    {
                        WorkflowId = s_workflowId,
                        Name = "Plank",
                        ActiveFlag = true,
                        ETag = "w",
                        Stages =
                        [
                            new WorkflowStageResponse { StageId = s_cut, Name = "Cut", SequenceOrder = 1 },
                            new WorkflowStageResponse { StageId = s_dry, Name = "Dry", SequenceOrder = 2 },
                        ],
                    },
                ],
                TotalCount = 1,
                PageNumber = 1,
                PageSize = 200,
            }));

        public Task<ApiResult<PagedResponse<ProductionBatchResponse>>> ListBatchesAsync(ProductionBatchListQuery query, CancellationToken cancellationToken = default)
        {
            BatchListCalls++;
            return Task.FromResult(ApiResult.Success(new PagedResponse<ProductionBatchResponse>
            {
                Items = NoBatches ? [] : [Detail],
                TotalCount = NoBatches ? 0 : 1,
                PageNumber = 1,
                PageSize = 200,
            }));
        }

        public Task<ApiResult<ProductionBatchDetailResponse>> GetBatchAsync(Guid batchId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(Detail));

        public Task<ApiResult<CreatedResource>> CreateBatchAsync(CreateBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            Creations.Add(new CreateCall(request, idempotencyKey));
            return Task.FromResult(CreateResults.Dequeue());
        }

        public Task<ApiResult<CompleteBatchResponse>> CompleteBatchAsync(Guid batchId, CompleteBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            Completions.Add(new CompleteCall(batchId, request, idempotencyKey));
            return Task.FromResult(CompleteResults.Dequeue());
        }

        public Task<ApiResult<LineProgressResponse>> TransitionLineAsync(Guid batchId, Guid lineId, StageTransitionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            Transitions.Add(new TransitionCall(lineId, request, eTag, idempotencyKey));
            return Task.FromResult(TransitionResults.Dequeue());
        }

        public Task<ApiResult<LineProgressResponse>> CorrectLineAsync(Guid batchId, Guid lineId, StageCorrectionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            Corrections.Add(new CorrectionCall(lineId, request, eTag, idempotencyKey));
            return Task.FromResult(CorrectionResults.Dequeue());
        }

        public Task<ApiResult<SplitLineResponse>> SplitLineAsync(Guid batchId, Guid lineId, SplitLineContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            Splits.Add(new SplitCall(lineId, request, eTag, idempotencyKey));
            return Task.FromResult(SplitResults.Dequeue());
        }

        public Task<ApiResult<WorkflowResponse>> GetWorkflowAsync(Guid workflowId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateWorkflowAsync(CreateWorkflowContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> UpdateWorkflowAsync(Guid workflowId, UpdateWorkflowContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<IReadOnlyList<StageHistoryEntryResponse>>> GetLineHistoryAsync(Guid batchId, Guid lineId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
