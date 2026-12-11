using AngleSharp.Dom;
using Bunit;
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
/// Component tests for the selection checkboxes and the Bulk_Action_Bar of the Workshop table (requirements 3.1 to 3.7,
/// 3.11, 3.13, 3.16, 3.17 and 10.6).
/// </summary>
public sealed class WorkshopBulkAdvanceComponentTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_workflowId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid s_cut = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid s_dry = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid s_finish = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000003");
    private static readonly Guid s_batchId = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid s_lineA = Guid.Parse("eeeeeeee-0000-0000-0000-00000000000a");
    private static readonly Guid s_lineB = Guid.Parse("eeeeeeee-0000-0000-0000-00000000000b");
    private static readonly Guid s_lineC = Guid.Parse("eeeeeeee-0000-0000-0000-00000000000c");
    private static readonly Guid s_lineD = Guid.Parse("eeeeeeee-0000-0000-0000-00000000000d");
    private static readonly Guid s_plankVariant = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid s_trayVariant = Guid.Parse("cccccccc-0000-0000-0000-000000000002");
    private static readonly Guid s_plankProduct = Guid.Parse("cccccccc-0000-0000-0000-0000000000a1");
    private static readonly Guid s_trayProduct = Guid.Parse("cccccccc-0000-0000-0000-0000000000a2");

    private readonly BunitContext _context = new();
    private readonly FakeProduction _production = new();
    private readonly FakeLineAdvance _advance = new();

    public WorkshopBulkAdvanceComponentTests()
    {
        _context.Services.AddSingleton<IProductionApiClient>(_production);
        _context.Services.AddSingleton<IDashboardApiClient>(new FakeDashboard());
        _context.Services.AddSingleton<ICatalogApiClient>(new FakeCatalog());
        _context.Services.AddSingleton<ILineAdvanceService>(_advance);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
        _context.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(s_now));
        _context.Services.AddScoped<WorkshopBoardLoader>();
        _context.Services.AddScoped<BulkAdvanceRunner>();
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Table_Loaded_GivesEachRowCheckboxAnAccessibleNameWithProductAndVariantAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();

        string[] names = [.. page.FindAll("tr.queue-row input.form-check-input[type=checkbox]").Select(box => box.GetAttribute("aria-label")!)];

        Assert.Equal(4, names.Length);
        Assert.Contains("Select Plank Board Small", names);
        Assert.Contains("Select Serving Tray Large", names);
        Assert.All(page.FindAll("tr.queue-row input[type=checkbox]"), box => Assert.Equal("LABEL", box.ParentElement!.TagName));
        Assert.Contains("touch-target-check", page.Find($"#queue-{s_lineA:N} label").ClassList);
    }

    [Fact]
    public async Task Bar_NothingSelected_IsHiddenAndAppearsWithASelectionAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();
        Assert.Empty(page.FindAll("#bulk-bar"));

        Select(page, s_lineA);

        IElement bar = page.Find("#bulk-bar");
        Assert.Equal("region", bar.GetAttribute("role"));
        Assert.Equal("Bulk actions", bar.GetAttribute("aria-label"));
        Assert.Contains("bulk-bar", bar.ClassList);
        Assert.DoesNotContain("cost", bar.TextContent, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task HeaderCheckbox_WithAFilter_SelectsOnlyTheShownRowsAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();
        page.Find("#queue-search").Input("Plank");

        page.Find("#queue-select-all").Change(true);

        Assert.Contains("2 lines selected", page.Find("#bulk-summary").TextContent, StringComparison.Ordinal);
        Assert.True(page.Find("#queue-select-all").HasAttribute("checked"));
        page.Find("#queue-search").Input(string.Empty);
        Assert.Contains("2 lines selected", page.Find("#bulk-summary").TextContent, StringComparison.Ordinal);
        Assert.True(IsChecked(page, s_lineA));
        Assert.True(IsChecked(page, s_lineC));
        Assert.False(IsChecked(page, s_lineB));
        Assert.False(IsChecked(page, s_lineD));
        Assert.False(page.Find("#queue-select-all").HasAttribute("checked"));
    }

    [Fact]
    public async Task HeaderCheckbox_EveryShownRowSelected_ClearsTheSelectionAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();
        page.Find("#queue-select-all").Change(true);
        Assert.Contains("4 lines selected", page.Find("#bulk-summary").TextContent, StringComparison.Ordinal);

        page.Find("#queue-select-all").Change(false);

        Assert.Empty(page.FindAll("#bulk-bar"));
    }

    [Fact]
    public async Task Bar_MixedSelection_ShowsCountsAndSkipReasonsAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();

        Select(page, s_lineA);
        Select(page, s_lineC);
        Select(page, s_lineD);

        Assert.Contains("3 lines selected", page.Find("#bulk-summary").TextContent, StringComparison.Ordinal);
        Assert.Contains("7 units", page.Find("#bulk-summary").TextContent, StringComparison.Ordinal);
        Assert.Equal("1 will advance, 2 skipped", page.Find("#bulk-plan").TextContent.Trim());
        Assert.Equal("1 waiting, 1 at last stage", page.Find("#bulk-skipped summary").TextContent.Trim());
        string[] skipped = [.. page.FindAll("#bulk-skipped li").Select(item => item.TextContent.Trim())];
        Assert.Equal(["Plank Board Small: waiting", "Serving Tray Large: at last stage"], skipped);
        Assert.Equal("Advance 1 line (4 units)", page.Find("#bulk-advance").TextContent.Trim());
        Assert.False(page.Find("#bulk-advance").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Bar_OnlySkippedLinesSelected_DisablesAdvanceAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();

        Select(page, s_lineC);

        Assert.Equal("0 will advance, 1 skipped", page.Find("#bulk-plan").TextContent.Trim());
        Assert.True(page.Find("#bulk-advance").HasAttribute("disabled"));
        Assert.Equal("Advance 0 lines (0 units)", page.Find("#bulk-advance").TextContent.Trim());
    }

    [Fact]
    public async Task Advance_TwoReadyLines_CallsTheServiceOncePerLineInOrderThenReloadsOnceAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();
        Select(page, s_lineA);
        Select(page, s_lineB);

        page.Find("#bulk-advance").Click();

        await page.WaitForAssertionAsync(() => Assert.Empty(page.FindAll("#bulk-bar")), TimeSpan.FromSeconds(5));
        Assert.Equal([s_lineA, s_lineB], _advance.Calls.Select(call => call.Line.LineId));
        Assert.Equal(["etag-a", "etag-b"], _advance.Calls.Select(call => call.Line.ETag));
        Assert.Equal(2, _advance.Calls.Select(call => call.IdempotencyKey).Distinct().Count());
        Assert.All(_advance.Calls, call => Assert.Null(call.OverrideReason));
        Assert.Equal(2, _production.BatchListCalls);
        Assert.Equal("Advanced 2 lines.", page.Find("#bulk-status").TextContent.Trim());
        Assert.Equal("polite", page.Find("#bulk-status").GetAttribute("aria-live"));
        Assert.Equal("status", page.Find("#bulk-status").GetAttribute("role"));
        Assert.Contains("Advanced 2 lines", page.Find("#workshop-toast").TextContent, StringComparison.Ordinal);
        Assert.False(IsChecked(page, s_lineA));
    }

    [Fact]
    public async Task Advance_CallPending_ShowsProgressAndDisablesTheButtonsAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();
        TaskCompletionSource<AdvanceOutcome> gate = _advance.Gate(s_lineA);
        Select(page, s_lineA);
        Select(page, s_lineB);

        page.Find("#bulk-advance").Click();

        await page.WaitForAssertionAsync(() => Assert.Equal("Advancing 1 of 2", page.Find("#bulk-progress").TextContent.Trim()), TimeSpan.FromSeconds(5));
        Assert.True(page.Find("#bulk-advance").HasAttribute("disabled"));
        Assert.True(page.Find("#bulk-clear").HasAttribute("disabled"));
        Assert.Single(_advance.Calls);
        gate.SetResult(Success());
        await page.WaitForAssertionAsync(() => Assert.Empty(page.FindAll("#bulk-bar")), TimeSpan.FromSeconds(5));
        Assert.Equal(2, _advance.Calls.Count);
    }

    [Fact]
    public async Task Advance_OneLineFails_ListsItKeepsItSelectedAndRetryReusesTheKeyAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();
        _advance.Script(s_lineB, new AdvanceOutcome(null, AdvanceFailure.Connectivity, Error(ApiErrorKind.Connectivity)));
        Select(page, s_lineA);
        Select(page, s_lineB);

        page.Find("#bulk-advance").Click();

        await page.WaitForAssertionAsync(() => Assert.NotNull(page.Find("#bulk-retry")), TimeSpan.FromSeconds(5));
        string failure = Assert.Single(page.FindAll("#bulk-failures li")).TextContent;
        Assert.Contains("Serving Tray Large", failure, StringComparison.Ordinal);
        Assert.False(IsChecked(page, s_lineA));
        Assert.True(IsChecked(page, s_lineB));
        Assert.Equal("Advanced 1 line. 1 failed.", page.Find("#bulk-status").TextContent.Trim());
        Assert.Equal(2, _production.BatchListCalls);

        page.Find("#bulk-retry").Click();

        await page.WaitForAssertionAsync(() => Assert.Empty(page.FindAll("#bulk-bar")), TimeSpan.FromSeconds(5));
        string[] keys = [.. _advance.Calls.Where(call => call.Line.LineId == s_lineB).Select(call => call.IdempotencyKey)];
        Assert.Equal(2, keys.Length);
        Assert.Equal(keys[0], keys[1]);
        Assert.Single(_advance.Calls, call => call.Line.LineId == s_lineA);
        Assert.Equal(3, _production.BatchListCalls);
        Assert.Equal("Advanced 1 line.", page.Find("#bulk-status").TextContent.Trim());
    }

    [Fact]
    public async Task Advance_LineChangedByAnotherUser_ReportsItAndOffersNoRetryAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();
        _advance.Script(s_lineB, new AdvanceOutcome(null, AdvanceFailure.Stale, Error(ApiErrorKind.StaleVersion)));
        Select(page, s_lineA);
        Select(page, s_lineB);

        page.Find("#bulk-advance").Click();

        await page.WaitForAssertionAsync(() => Assert.NotNull(page.Find("#bulk-failures")), TimeSpan.FromSeconds(5));
        string stale = Assert.Single(page.FindAll("#bulk-failures li")).TextContent;
        Assert.Contains("Serving Tray Large", stale, StringComparison.Ordinal);
        Assert.Contains("Changed by someone else", stale, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#bulk-retry"));
        Assert.True(IsChecked(page, s_lineB));
        Assert.Equal(2, _advance.Calls.Count);
        Assert.Equal(2, _production.BatchListCalls);
    }

    [Fact]
    public async Task Selection_FilterHidesASelectedRow_RemovesItFromTheSelectionAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();
        Select(page, s_lineA);
        Select(page, s_lineB);
        Assert.Contains("2 lines selected", page.Find("#bulk-summary").TextContent, StringComparison.Ordinal);

        page.Find("#queue-search").Input("Plank");

        Assert.Contains("1 line selected", page.Find("#bulk-summary").TextContent, StringComparison.Ordinal);
        page.Find("#queue-search").Input(string.Empty);
        Assert.Contains("1 line selected", page.Find("#bulk-summary").TextContent, StringComparison.Ordinal);
        Assert.False(IsChecked(page, s_lineB));
    }

    [Fact]
    public async Task Checkbox_Clicked_DoesNotOpenTheDetailsPanelAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();

        page.Find($"#queue-{s_lineA:N} input[type=checkbox]").Click();
        page.Find($"#queue-{s_lineA:N} label").Click();
        Select(page, s_lineA);

        Assert.Empty(page.FindAll("#production-details"));
    }

    [Fact]
    public async Task ClearSelection_Clicked_EmptiesTheSelectionAndHidesTheBarAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();
        Select(page, s_lineA);
        Select(page, s_lineB);

        page.Find("#bulk-clear").Click();

        Assert.Empty(page.FindAll("#bulk-bar"));
        Assert.False(IsChecked(page, s_lineA));
        Assert.Empty(_advance.Calls);
    }

    [Fact]
    public async Task Table_Loaded_GivesEveryTouchControlTheTouchTargetClassAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync("Owner");

        Assert.Contains("touch-target-check", page.Find("#queue-select-all").ParentElement!.ClassList);
        Assert.All(page.FindAll("tr.queue-row td.queue-select label"), label => Assert.Contains("touch-target-check", label.ClassList));
        Assert.Contains("touch-target", page.Find("#view-table").ClassList);
        Assert.Contains("touch-target", page.Find("#view-board").ClassList);
        Assert.Contains("touch-target-switch", page.Find("#queue-grouped").ParentElement!.ClassList);
        Assert.Contains("touch-target-label", page.Find("label[for=queue-grouped]").ClassList);
        Assert.Contains("touch-target", page.Find($"#queue-{s_lineA:N} button.btn-primary").ClassList);
        IElement overrideButton = page.Find($"#queue-{s_lineC:N} .queue-action button");
        Assert.Contains("Override", overrideButton.TextContent, StringComparison.Ordinal);
        Assert.Contains("touch-target", overrideButton.ClassList);
        IElement lastStage = page.Find($"#queue-{s_lineD:N} .queue-action button");
        Assert.Contains("Complete batch", lastStage.TextContent, StringComparison.Ordinal);
        Assert.Contains("touch-target", lastStage.ClassList);
    }

    [Fact]
    public async Task Bar_Selected_GivesEveryBarButtonTheTouchTargetClassAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();

        Select(page, s_lineA);

        Assert.Contains("touch-target", page.Find("#bulk-advance").ClassList);
        Assert.Contains("touch-target", page.Find("#bulk-clear").ClassList);
    }

    [Fact]
    public async Task Board_Opened_GivesCardActionsTheTouchTargetClassAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();

        page.Find("#view-board").Click();

        Assert.Contains("touch-target", page.Find($"#card-{s_lineA:N} button.btn-primary").ClassList);
        IElement lastStage = page.Find($"#card-{s_lineD:N} .line-card-action button");
        Assert.Contains("Complete batch", lastStage.TextContent, StringComparison.Ordinal);
        Assert.Contains("touch-target", lastStage.ClassList);
    }

    [Fact]
    public async Task Advance_SingleRowAdvance_AnnouncesTheResultInTheOnePoliteRegionAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();

        page.Find($"#queue-{s_lineA:N} button.btn-primary").Click();

        await page.WaitForAssertionAsync(() => Assert.Equal("Advanced 4 units of Plank Board to Dry.", page.Find("#bulk-status").TextContent.Trim()), TimeSpan.FromSeconds(5));
        Assert.Single(page.FindAll("[aria-live=polite]"), region => region.TextContent.Contains("Advanced 4 units", StringComparison.Ordinal));
        Assert.Equal("status", page.Find("#bulk-status").GetAttribute("role"));
        Assert.Equal("off", page.Find("#workshop-toast").GetAttribute("aria-live"));
        Assert.Contains("Advanced 4 units of Plank Board to Dry.", page.Find("#workshop-toast").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Advance_SingleCardAdvance_AnnouncesTheResultInTheStatusRegionAsync()
    {
        IRenderedComponent<WorkshopBoard> page = await RenderBoardAsync();
        page.Find("#view-board").Click();

        page.Find($"#card-{s_lineA:N} button.btn-primary").Click();

        await page.WaitForAssertionAsync(() => Assert.Equal("Advanced 4 units of Plank Board to Dry.", page.Find("#bulk-status").TextContent.Trim()), TimeSpan.FromSeconds(5));
    }

    private static void Select(IRenderedComponent<WorkshopBoard> page, Guid lineId) =>
        page.Find($"#queue-{lineId:N} input[type=checkbox]").Change(true);

    private static bool IsChecked(IRenderedComponent<WorkshopBoard> page, Guid lineId) =>
        page.Find($"#queue-{lineId:N} input[type=checkbox]").HasAttribute("checked");

    private static AdvanceOutcome Success() => new(new LineProgressResponse { ETag = "new" }, AdvanceFailure.None, null);

    private static ApiError Error(ApiErrorKind kind) => new(kind, StatusCode: null, ErrorCode: null, "t", Detail: null, CorrelationId: null);

    private async Task<IRenderedComponent<WorkshopBoard>> RenderBoardAsync(string role = "Staff")
    {
        var session = new AuthSession(new FakeAuth(role));
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        await page.WaitForAssertionAsync(() => Assert.Equal(4, page.FindAll("tr.queue-row").Count), TimeSpan.FromSeconds(5));
        return page;
    }

    private static ProductionBatchLineResponse Line(Guid lineId, Guid variantId, Guid stageId, int quantity, string eTag, DateTimeOffset? waitUntil = null) => new()
    {
        LineId = lineId,
        VariantId = variantId,
        PlannedQuantity = quantity,
        CurrentStageId = stageId,
        WaitUntilUtc = waitUntil,
        ETag = eTag,
    };

    // A ready, a ready, a waiting and a last-stage line.
    private static ProductionBatchDetailResponse SampleBatch() => new()
    {
        BatchId = s_batchId,
        WorkflowId = s_workflowId,
        Status = "Planned",
        Priority = 1,
        PlannedQuantity = 10,
        ETag = "etag-batch",
        Lines =
        [
            Line(s_lineA, s_plankVariant, s_cut, 4, "etag-a"),
            Line(s_lineB, s_trayVariant, s_cut, 3, "etag-b"),
            Line(s_lineC, s_plankVariant, s_dry, 2, "etag-c", s_now.AddHours(2)),
            Line(s_lineD, s_trayVariant, s_finish, 1, "etag-d"),
        ],
    };

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed class FakeAuth(string role) : IAuthApiClient
    {
        public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "a@b.test", Role = role }));
    }

    // Records every call. A call succeeds unless a script or a gate says otherwise.
    private sealed class FakeLineAdvance : ILineAdvanceService
    {
        private readonly Dictionary<Guid, Queue<AdvanceOutcome>> _scripts = [];
        private readonly Dictionary<Guid, TaskCompletionSource<AdvanceOutcome>> _gates = [];

        public List<AdvanceRequest> Calls { get; } = [];

        public void Script(Guid lineId, params AdvanceOutcome[] outcomes) => _scripts[lineId] = new Queue<AdvanceOutcome>(outcomes);

        public TaskCompletionSource<AdvanceOutcome> Gate(Guid lineId) =>
            _gates[lineId] = new TaskCompletionSource<AdvanceOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<AdvanceOutcome> AdvanceAsync(AdvanceRequest request, CancellationToken cancellationToken)
        {
            Calls.Add(request);
            if (_gates.TryGetValue(request.Line.LineId, out TaskCompletionSource<AdvanceOutcome>? gate))
            {
                return gate.Task;
            }

            return Task.FromResult(
                _scripts.TryGetValue(request.Line.LineId, out Queue<AdvanceOutcome>? queue) && queue.Count > 0 ? queue.Dequeue() : Success());
        }
    }

    private sealed class FakeDashboard : IDashboardApiClient
    {
        public Task<ApiResult<DashboardResponse>> GetDashboardAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new DashboardResponse
            {
                GeneratedAtUtc = s_now,
                BusinessToday = new DateOnly(2026, 3, 1),
                NextEvents = [],
                ProductionDeadlines = [],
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
                Items = [Variant(s_plankVariant, s_plankProduct, "SKU-P", "Small"), Variant(s_trayVariant, s_trayProduct, "SKU-T", "Large")],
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
            Task.FromResult(ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>([]));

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

        private static VariantResponse Variant(Guid variantId, Guid productId, string sku, string name) => new()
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

        public Task<ApiResult<PagedResponse<ProductionBatchResponse>>> ListBatchesAsync(ProductionBatchListQuery query, CancellationToken cancellationToken = default)
        {
            BatchListCalls++;
            return Task.FromResult(ApiResult.Success(new PagedResponse<ProductionBatchResponse> { Items = [SampleBatch()], TotalCount = 1, PageNumber = 1, PageSize = 200 }));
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

        public Task<ApiResult<IReadOnlyList<StageHistoryEntryResponse>>> GetLineHistoryAsync(Guid batchId, Guid lineId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
