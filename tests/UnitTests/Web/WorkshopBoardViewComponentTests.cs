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
using PenguinPlank.Web.Pages.Operations;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for the View_Switcher and the Board view of the Workshop (requirements 3.18, 4.1 to 4.18, 11.1 and
/// 11.2). Requirements 4.19 and 4.20 are CSS and are checked in the browser tests.
/// </summary>
public sealed class WorkshopBoardViewComponentTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly s_target = new(2026, 3, 6);
    private static readonly Guid s_workflowId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid s_cut = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid s_dry = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid s_finish = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000003");
    private static readonly Guid s_removedStage = Guid.Parse("bbbbbbbb-0000-0000-0000-0000000000ff");
    private static readonly Guid s_batchId = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid s_lineA = Guid.Parse("eeeeeeee-0000-0000-0000-00000000000a");
    private static readonly Guid s_lineB = Guid.Parse("eeeeeeee-0000-0000-0000-00000000000b");
    private static readonly Guid s_lineC = Guid.Parse("eeeeeeee-0000-0000-0000-00000000000c");
    private static readonly Guid s_lineD = Guid.Parse("eeeeeeee-0000-0000-0000-00000000000d");
    private static readonly Guid s_lineE = Guid.Parse("eeeeeeee-0000-0000-0000-00000000000e");
    private static readonly Guid s_plankVariant = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid s_trayVariant = Guid.Parse("cccccccc-0000-0000-0000-000000000002");
    private static readonly Guid s_plankProduct = Guid.Parse("cccccccc-0000-0000-0000-0000000000a1");
    private static readonly Guid s_trayProduct = Guid.Parse("cccccccc-0000-0000-0000-0000000000a2");
    private static readonly Guid s_walnut = Guid.Parse("77777777-0000-0000-0000-000000000001");

    private readonly BunitContext _context = new();
    private readonly FakeProduction _production = new();
    private readonly FakeLineAdvance _advance = new();
    private readonly FakeDashboard _dashboard = new();

    public WorkshopBoardViewComponentTests()
    {
        _context.Services.AddSingleton<IProductionApiClient>(_production);
        _context.Services.AddSingleton<IProductionAttachmentApiClient>(new FakeProductionAttachmentClient());
        _context.Services.AddSingleton<IDashboardApiClient>(_dashboard);
        _context.Services.AddSingleton<ICatalogApiClient>(new FakeCatalog());
        _context.Services.AddSingleton<ILineAdvanceService>(_advance);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
        _context.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(s_now));
        _context.Services.AddScoped<WorkshopBoardLoader>();
        _context.Services.AddScoped<BulkAdvanceRunner>();
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Render_NoViewParameter_ShowsTheTableAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop");

        Assert.NotEmpty(page.FindAll("#production-queue"));
        Assert.Empty(page.FindAll("#queue-board"));
        Assert.Equal("true", page.Find("#view-table").GetAttribute("aria-pressed"));
        Assert.Equal("false", page.Find("#view-board").GetAttribute("aria-pressed"));
        Assert.NotEmpty(page.FindAll("#queue-grouped"));
    }

    [Theory]
    [InlineData("board", true)]
    [InlineData("BOARD", true)]
    [InlineData("table", false)]
    [InlineData("kanban", false)]
    [InlineData("", false)]
    public async Task Render_ViewParameter_OpensTheMatchingViewAsync(string value, bool expectBoard)
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync($"workshop?view={value}");

        Assert.Equal(expectBoard, page.FindAll("#queue-board").Count == 1);
        Assert.Equal(!expectBoard, page.FindAll("#production-queue").Count == 1);
        Assert.Equal(expectBoard ? "true" : "false", page.Find("#view-board").GetAttribute("aria-pressed"));
    }

    [Fact]
    public async Task ViewSwitcher_Rendered_IsAnAccessibleGroupOfTouchTargetButtonsAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop");

        IElement group = page.Find("#view-table").ParentElement!;
        Assert.Equal("group", group.GetAttribute("role"));
        Assert.Equal("View", group.GetAttribute("aria-label"));
        Assert.Contains("btn-group", group.ClassList);
        Assert.Contains("btn-dark", page.Find("#view-table").ClassList);
        Assert.Contains("btn-outline-secondary", page.Find("#view-board").ClassList);
        Assert.All(group.QuerySelectorAll("button"), button => Assert.Contains("touch-target", button.ClassList));
        Assert.Equal("Table", page.Find("#view-table").TextContent.Trim());
        Assert.Equal("Board", page.Find("#view-board").TextContent.Trim());
    }

    [Fact]
    public async Task SwitchToBoard_Clicked_ShowsColumnsHidesTheGroupToggleAndKeepsOtherParametersInTheAddressAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?order=stock");

        page.Find("#view-board").Click();

        Assert.Equal("true", page.Find("#view-board").GetAttribute("aria-pressed"));
        Assert.Equal("false", page.Find("#view-table").GetAttribute("aria-pressed"));
        Assert.Contains("btn-dark", page.Find("#view-board").ClassList);
        Assert.NotEmpty(page.FindAll("#queue-board .queue-board-column"));
        Assert.Empty(page.FindAll("#production-queue"));
        Assert.Empty(page.FindAll("#queue-grouped"));
        Assert.EndsWith("/workshop?order=stock&view=board", Navigation().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SwitchToTable_Clicked_RemovesTheViewParameterAndBringsTheGroupToggleBackAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?order=stock&view=board");

        page.Find("#view-table").Click();

        Assert.NotEmpty(page.FindAll("#production-queue"));
        Assert.Empty(page.FindAll("#queue-board"));
        Assert.NotEmpty(page.FindAll("#queue-grouped"));
        Assert.EndsWith("/workshop?order=stock", Navigation().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SwitchView_LineSelected_ClearsTheSelectionAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop");
        page.Find($"#queue-{s_lineA:N} input[type=checkbox]").Change(true);
        Assert.NotEmpty(page.FindAll("#bulk-bar"));

        page.Find("#view-board").Click();
        Assert.Empty(page.FindAll("#bulk-bar"));
        page.Find("#view-table").Click();

        Assert.Empty(page.FindAll("#bulk-bar"));
        Assert.False(page.Find($"#queue-{s_lineA:N} input[type=checkbox]").HasAttribute("checked"));
    }

    [Fact]
    public async Task SwitchView_FilterSet_KeepsTheFilterAndDoesNotReloadTheDataAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop");
        page.Find("#queue-search").Input("Plank");
        Assert.Equal(1, _production.BatchListCalls);

        page.Find("#view-board").Click();

        Assert.Equal("Plank", page.Find("#queue-search").GetAttribute("value"));
        Assert.Equal(1, _production.BatchListCalls);
        Assert.Equal([s_lineA, s_lineC], CardIds(page));
        Assert.Contains("Showing", page.Find("#queue-shown").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Board_Opened_GroupsLinesByStageWithUnitTotalsInStageOrderAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        IElement[] columns = [.. page.FindAll("#queue-board .queue-board-column")];

        Assert.Equal(
            ["Cut|7 units", "Dry|2 units", "Finish|1 unit", "Stage no longer in workflow|5 units"],
            columns.Select(column => $"{column.QuerySelector(".queue-board-column-name")!.TextContent.Trim()}|{column.QuerySelector(".queue-board-column-units")!.TextContent.Trim()}"));
        Assert.Equal([s_lineA, s_lineB], CardIds(columns[0]));
        Assert.Equal([s_lineC], CardIds(columns[1]));
        Assert.Equal([s_lineD], CardIds(columns[2]));
        Assert.Equal([s_lineE], CardIds(columns[3]));
    }

    [Fact]
    public async Task Card_ReadyLine_ShowsProductVariantQuantityTargetWorkflowProgressAndAdvanceAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        IElement card = Card(page, s_lineA);

        Assert.Equal("Plank Board", card.QuerySelector("button.queue-product")!.TextContent.Trim());
        Assert.Contains("Small", card.TextContent, StringComparison.Ordinal);
        Assert.Contains("4 units", card.TextContent, StringComparison.Ordinal);
        Assert.Contains(ProductionQueueText.Target(s_target), card.TextContent, StringComparison.Ordinal);
        Assert.Contains("Shop line", card.QuerySelector(".text-body-secondary")!.TextContent, StringComparison.Ordinal);
        Assert.NotNull(card.QuerySelector(".stage-progress"));
        IElement advance = card.QuerySelector(".stage-advance button")!;
        Assert.Equal("Advance to Dry", advance.TextContent.Trim());
        Assert.Contains("btn-primary", advance.ClassList);
        Assert.Contains("btn-sm", advance.ClassList);
        Assert.Empty(card.QuerySelectorAll(".badge"));
        Assert.DoesNotContain("cost", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Card_WaitingLine_ShowsWaitingBadgeAndRemainingTimeWithoutAButtonAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        IElement action = Card(page, s_lineC).QuerySelector(".line-card-action")!;

        Assert.Equal("Waiting", action.QuerySelector(".badge")!.TextContent.Trim());
        Assert.Contains(WaitDisplay.FormatRemaining(TimeSpan.FromHours(2)), action.TextContent, StringComparison.Ordinal);
        Assert.Empty(action.QuerySelectorAll("button"));
    }

    [Fact]
    public async Task Card_BlockedLine_ShowsBlockedBadgeAndADetailsButtonThatOpensTheDetailsAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");
        IElement action = Card(page, s_lineE).QuerySelector(".line-card-action")!;

        Assert.Equal("Blocked", action.QuerySelector(".badge")!.TextContent.Trim());
        Assert.Empty(action.QuerySelectorAll(".stage-advance"));
        action.QuerySelector("button")!.Click();

        Assert.NotEmpty(page.FindAll("#production-details"));
    }

    [Fact]
    public async Task Card_LastStageLine_ShowsCompleteBatchThatOpensTheDetailsAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");
        IElement action = Card(page, s_lineD).QuerySelector(".line-card-action")!;

        IElement button = Assert.Single(action.QuerySelectorAll("button"));
        Assert.Equal("Complete batch", button.TextContent.Trim());
        Assert.Empty(action.QuerySelectorAll(".stage-advance"));
        button.Click();

        Assert.NotEmpty(page.FindAll("#production-details"));
        Assert.Empty(_advance.Calls);
    }

    [Fact]
    public async Task Card_OverdueBatch_IsMarkedWithATextBadgeAndDangerStyleAsync()
    {
        _dashboard.Overdue = true;
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        IElement card = Card(page, s_lineA);

        Assert.Contains("is-overdue", card.ClassList);
        Assert.Contains(card.QuerySelectorAll(".badge"), badge => badge.TextContent.Trim() == "Overdue");
        Assert.NotEmpty(card.QuerySelectorAll(".text-danger"));
    }

    [Fact]
    public async Task Card_BatchNotOverdue_HasNoOverdueMarkingAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        Assert.Empty(page.FindAll("#queue-board .is-overdue"));
        Assert.DoesNotContain("Overdue", page.Find("#queue-board").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Card_ReworkLine_ShowsTheReworkBadgeOnlyOnThatCardAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        Assert.Contains(Card(page, s_lineB).QuerySelectorAll(".badge"), badge => badge.TextContent.Trim() == "Rework");
        Assert.DoesNotContain("Rework", Card(page, s_lineA).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Card_VariantWithWood_ShowsTheWoodBadgeAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        await page.WaitForAssertionAsync(
            () => Assert.Equal("Walnut", Assert.Single(Card(page, s_lineA).QuerySelectorAll(".wood-badge")).TextContent.Trim()),
            TimeSpan.FromSeconds(5));
        Assert.Empty(Card(page, s_lineB).QuerySelectorAll(".wood-badge"));
    }

    [Fact]
    public async Task Card_ProductNameClicked_OpensTheDetailsPanelAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        Card(page, s_lineA).QuerySelector("button.queue-product")!.Click();

        Assert.NotEmpty(page.FindAll("#production-details"));
        Assert.Equal("true", Card(page, s_lineA).QuerySelector("button.queue-product")!.GetAttribute("aria-expanded"));
    }

    [Fact]
    public async Task Card_BodyClicked_OpensTheDetailsPanelAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        Card(page, s_lineB).Click();

        Assert.NotEmpty(page.FindAll("#production-details"));
    }

    [Fact]
    public async Task Card_AdvanceClicked_CallsTheServiceWithTheLineETagAndReloadsWithAMessageAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        Card(page, s_lineA).QuerySelector(".stage-advance button")!.Click();

        await page.WaitForAssertionAsync(() => Assert.Equal(2, _production.BatchListCalls), TimeSpan.FromSeconds(5));
        AdvanceRequest call = Assert.Single(_advance.Calls);
        Assert.Equal(s_lineA, call.Line.LineId);
        Assert.Equal("etag-a", call.Line.ETag);
        Assert.Null(call.OverrideReason);
        Assert.Equal("Advanced 4 units of Plank Board to Dry.", page.Find("#workshop-toast").TextContent.Trim().Replace("Dismiss message", string.Empty, StringComparison.Ordinal).Trim());
        Assert.Empty(page.FindAll("#production-details"));
        Assert.NotEmpty(page.FindAll("#queue-board"));
    }

    [Fact]
    public async Task Board_FilterApplied_NarrowsTheCardsAndClearFiltersRestoresThemAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");
        Assert.Equal(5, CardIds(page).Count);

        page.Find("#queue-search").Input("Serving");

        Assert.Equal([s_lineB, s_lineD, s_lineE], CardIds(page));
        Assert.Equal(["Cut", "Finish", "Stage no longer in workflow"], page.FindAll(".queue-board-column-name").Select(name => name.TextContent.Trim()));
        Assert.Contains("Showing 9 units of 15 units.", page.Find("#queue-shown").TextContent, StringComparison.Ordinal);

        page.Find("#queue-clear").Click();

        Assert.Equal(5, CardIds(page).Count);
        Assert.Empty(page.FindAll("#queue-shown"));
    }

    [Fact]
    public async Task Board_QuickFilterReady_ShowsOnlyAdvanceableCardsAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        page.Find("#quick-readytoadvance").Click();

        Assert.Equal([s_lineA, s_lineB], CardIds(page));
    }

    [Fact]
    public async Task Board_NothingMatches_ShowsTheNoMatchMessageInsteadOfColumnsAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board");

        page.Find("#queue-search").Input("zzz");

        Assert.NotEmpty(page.FindAll("#queue-no-match"));
        Assert.Empty(page.FindAll("#queue-board"));
        page.Find("#queue-no-match button").Click();
        Assert.Equal(5, CardIds(page).Count);
    }

    [Fact]
    public async Task Board_NothingInProduction_ShowsTheEmptyMessageAsync()
    {
        _production.NoBatches = true;

        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?view=board", expectedLines: 0);

        Assert.NotEmpty(page.FindAll("#queue-empty"));
        Assert.Empty(page.FindAll("#queue-board"));
    }

    [Fact]
    public async Task Board_ShowParameter_StillAppliesTheQuickFilterAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("workshop?show=waiting&view=board", expectedLines: 1);

        Assert.Equal([s_lineC], CardIds(page));
    }

    [Fact]
    public async Task Board_LineParameter_OpensTheDetailsAndMarksTheCardAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync($"workshop?view=board&line={s_lineB:D}");

        Assert.NotEmpty(page.FindAll("#production-details"));
        Assert.Contains("border-primary", Card(page, s_lineB).ClassList);
    }

    [Fact]
    public async Task Board_BatchParameter_OpensTheDetailsOfTheBatchAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync($"workshop?batch={s_batchId:D}&view=board");

        Assert.NotEmpty(page.FindAll("#production-details"));
        Assert.NotEmpty(page.FindAll("#queue-board"));
    }

    private static IReadOnlyList<Guid> CardIds(IRenderedComponent<WorkshopBoard> page) => CardIds(page.Find("#queue-board"));

    private static IReadOnlyList<Guid> CardIds(IElement scope) =>
        [.. scope.QuerySelectorAll("article.line-card").Select(card => Guid.ParseExact(card.Id!["card-".Length..], "N"))];

    private static IElement Card(IRenderedComponent<WorkshopBoard> page, Guid lineId) => page.Find($"#card-{lineId:N}");

    private NavigationManager Navigation() => _context.Services.GetRequiredService<NavigationManager>();

    private async Task<IRenderedComponent<WorkshopBoard>> RenderBoardAsync(string address, int expectedLines = 5)
    {
        var session = new AuthSession(new FakeAuth());
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);
        Navigation().NavigateTo(address);
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        await page.WaitForAssertionAsync(
            () =>
            {
                Assert.NotEmpty(page.FindAll("#queue-toolbar, #queue-empty"));
                Assert.Equal(expectedLines, page.FindAll("tr.queue-row, article.line-card").Count);
            },
            TimeSpan.FromSeconds(5));
        return page;
    }

    private static ProductionBatchLineResponse Line(Guid lineId, Guid variantId, Guid stageId, int quantity, string eTag, DateTimeOffset? waitUntil = null, int rework = 0) => new()
    {
        LineId = lineId,
        VariantId = variantId,
        PlannedQuantity = quantity,
        CurrentStageId = stageId,
        WaitUntilUtc = waitUntil,
        ReworkQuantity = rework,
        ETag = eTag,
    };

    // Two ready lines at Cut (one with rework), a waiting line at Dry, a last-stage line and a line at a removed stage.
    private static ProductionBatchDetailResponse SampleBatch() => new()
    {
        BatchId = s_batchId,
        WorkflowId = s_workflowId,
        Status = "Planned",
        Priority = 1,
        TargetDate = s_target,
        PlannedQuantity = 15,
        ETag = "etag-batch",
        Lines =
        [
            Line(s_lineA, s_plankVariant, s_cut, 4, "etag-a"),
            Line(s_lineB, s_trayVariant, s_cut, 3, "etag-b", rework: 1),
            Line(s_lineC, s_plankVariant, s_dry, 2, "etag-c", s_now.AddHours(2)),
            Line(s_lineD, s_trayVariant, s_finish, 1, "etag-d"),
            Line(s_lineE, s_trayVariant, s_removedStage, 5, "etag-e"),
        ],
    };

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed class FakeAuth : IAuthApiClient
    {
        public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "a@b.test", Role = "Staff" }));
    }

    private sealed class FakeLineAdvance : ILineAdvanceService
    {
        public List<AdvanceRequest> Calls { get; } = [];

        public Task<AdvanceOutcome> AdvanceAsync(AdvanceRequest request, CancellationToken cancellationToken)
        {
            Calls.Add(request);
            return Task.FromResult(new AdvanceOutcome(new LineProgressResponse { ETag = "new" }, AdvanceFailure.None, null));
        }
    }

    private sealed class FakeDashboard : IDashboardApiClient
    {
        public bool Overdue { get; set; }

        public Task<ApiResult<DashboardResponse>> GetDashboardAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new DashboardResponse
            {
                GeneratedAtUtc = s_now,
                BusinessToday = new DateOnly(2026, 3, 1),
                NextEvents = [],
                ProductionDeadlines = Overdue
                    ?
                    [
                        new DashboardBatchResponse
                        {
                            BatchId = s_batchId,
                            Priority = 1,
                            PlannedQuantity = 15,
                            RemainingQuantity = 15,
                            IsOverdue = true,
                            IsDueBeforeNextEvent = false,
                            Link = "/api/v1/production/batches",
                        },
                    ]
                    : [],
                BlockedStages = [],
                Shortages = [],
                MissingEquipment = [],
                UnpackedConsumables = [],
            }));

        public Task<ApiResult<IReadOnlyList<OrderDeadlineResponse>>> ListOrderDeadlinesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success<IReadOnlyList<OrderDeadlineResponse>>([]));

        public Task<ApiResult<PagedResponse<SearchResultResponse>>> SearchAsync(string text, PagingOptions? paging = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeCatalog : ICatalogApiClient
    {
        public Task<ApiResult<PagedResponse<VariantResponse>>> ListVariantsAsync(VariantListQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<VariantResponse>
            {
                Items =
                [
                    Variant(s_plankVariant, s_plankProduct, "SKU-P", "Small", [new WoodComponentContract { WoodSpeciesId = s_walnut, Proportion = 100m }]),
                    Variant(s_trayVariant, s_trayProduct, "SKU-T", "Large", []),
                ],
                TotalCount = 2,
                PageNumber = 1,
                PageSize = 200,
            }));

        public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<ProductResponse>
            {
                Items = [Product(s_plankProduct, "Plank Board"), Product(s_trayProduct, "Serving Tray")],
                TotalCount = 2,
                PageNumber = 1,
                PageSize = 200,
            }));

        public Task<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> ListWoodSpeciesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>([new WoodSpeciesNameResponse { Id = s_walnut, Name = "Walnut", IsArchived = false }]));

        public Task<ApiResult<ProductResponse>> GetProductAsync(Guid productId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateProductAsync(CreateProductContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> UpdateProductAsync(Guid productId, UpdateProductContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<VariantResponse>> GetVariantAsync(Guid variantId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateVariantAsync(CreateVariantContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> UpdateVariantAsync(Guid variantId, UpdateVariantContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<PagedResponse<PieceResponse>>> ListPiecesAsync(PieceListQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<PieceResponse>> GetPieceAsync(Guid pieceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreatePieceAsync(CreatePieceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        private static VariantResponse Variant(Guid variantId, Guid productId, string sku, string name, IReadOnlyList<WoodComponentContract> wood) => new()
        {
            VariantId = variantId,
            ProductId = productId,
            Sku = sku,
            Name = name,
            TrackingMode = "Quantity",
            UnitOfMeasure = "each",
            Currency = "USD",
            IsActive = true,
            ETag = "v",
            WoodComposition = wood,
        };

        private static ProductResponse Product(Guid productId, string name) => new()
        {
            ProductId = productId,
            Name = name,
            PublicationState = "Draft",
            IsActive = true,
            ETag = "p",
            CreatedAt = s_now,
            UpdatedAt = s_now,
        };
    }

    private sealed class FakeProduction : IProductionApiClient
    {
        public int BatchListCalls { get; private set; }

        public bool NoBatches { get; set; }

        public Task<ApiResult<PagedResponse<ProductionBatchResponse>>> ListBatchesAsync(ProductionBatchListQuery query, CancellationToken cancellationToken = default)
        {
            BatchListCalls++;
            return Task.FromResult(ApiResult.Success(new PagedResponse<ProductionBatchResponse>
            {
                Items = NoBatches ? [] : [SampleBatch()],
                TotalCount = NoBatches ? 0 : 1,
                PageNumber = 1,
                PageSize = 200,
            }));
        }

        public Task<ApiResult<PagedResponse<WorkflowResponse>>> ListWorkflowsAsync(bool includeInactive = false, PagingOptions? paging = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<WorkflowResponse>
            {
                Items =
                [
                    new WorkflowResponse
                    {
                        WorkflowId = s_workflowId,
                        Name = "Shop line",
                        ActiveFlag = true,
                        ETag = "w",
                        Stages =
                        [
                            new WorkflowStageResponse { StageId = s_cut, Name = "Cut", SequenceOrder = 1 },
                            new WorkflowStageResponse { StageId = s_dry, Name = "Dry", SequenceOrder = 2 },
                            new WorkflowStageResponse { StageId = s_finish, Name = "Finish", SequenceOrder = 3 },
                        ],
                    },
                ],
                TotalCount = 1,
                PageNumber = 1,
                PageSize = 200,
            }));

        public Task<ApiResult<ProductionBatchDetailResponse>> GetBatchAsync(Guid batchId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(SampleBatch()));

        public Task<ApiResult<IReadOnlyList<StageHistoryEntryResponse>>> GetLineHistoryAsync(Guid batchId, Guid lineId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success<IReadOnlyList<StageHistoryEntryResponse>>([]));

        public Task<ApiResult> CancelBatchAsync(Guid batchId, CancelBatchContract request, string eTag, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> UpdateBatchPlanAsync(Guid batchId, UpdateBatchPlanContract request, string eTag, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> DeleteBatchAsync(Guid batchId, string eTag, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateBatchAsync(CreateBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CompleteBatchResponse>> CompleteBatchAsync(Guid batchId, CompleteBatchContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<LineProgressResponse>> TransitionLineAsync(Guid batchId, Guid lineId, StageTransitionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<LineProgressResponse>> CorrectLineAsync(Guid batchId, Guid lineId, StageCorrectionContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<SplitLineResponse>> SplitLineAsync(Guid batchId, Guid lineId, SplitLineContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<WorkflowResponse>> GetWorkflowAsync(Guid workflowId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateWorkflowAsync(CreateWorkflowContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> UpdateWorkflowAsync(Guid workflowId, UpdateWorkflowContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
