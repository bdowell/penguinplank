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
using PenguinPlank.Web.Pages;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for advancing a line from the dashboard's "Workshop next actions" (requirements 7.1 to 7.12, 10.6):
/// which items offer a button, the immediate patch, the status message, and the board-only reload that never reads the
/// rate-limited dashboard endpoint again.
/// </summary>
public sealed class DashboardAdvanceComponentTests : IDisposable
{
    private static readonly DateTimeOffset s_now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_workflowId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid s_cut = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid s_dry = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid s_removedStage = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000099");
    private static readonly Guid s_batchId = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid s_readyLineId = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");
    private static readonly Guid s_waitingLineId = Guid.Parse("eeeeeeee-0000-0000-0000-000000000002");
    private static readonly Guid s_blockedLineId = Guid.Parse("eeeeeeee-0000-0000-0000-000000000003");
    private static readonly Guid s_lastLineId = Guid.Parse("eeeeeeee-0000-0000-0000-000000000004");
    private static readonly Guid s_variantId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid s_productId = Guid.Parse("cccccccc-0000-0000-0000-0000000000aa");

    private readonly BunitContext _context = new();
    private readonly FakeProduction _production = new();
    private readonly FakeDashboard _dashboard = new();
    private readonly FakeLineAdvance _advance;

    public DashboardAdvanceComponentTests()
    {
        _advance = new FakeLineAdvance(_production);
        _context.Services.AddSingleton<IProductionApiClient>(_production);
        _context.Services.AddSingleton<IDashboardApiClient>(_dashboard);
        _context.Services.AddSingleton<ICatalogApiClient>(new FakeCatalog());
        _context.Services.AddSingleton<ILineAdvanceService>(_advance);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
        _context.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(s_now));
        _context.Services.AddScoped<WorkshopBoardLoader>();
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Dashboard_ActionItems_OfferAButtonOnlyForReadyWorkAndALinkForTheLastStageAsync()
    {
        IRenderedComponent<Home> page = await RenderAsync();

        AngleSharp.Dom.IElement ready = page.Find($"#action-{s_readyLineId:N}");
        AngleSharp.Dom.IElement button = ready.QuerySelector("button")!;
        Assert.Equal("Advance to Dry", button.TextContent.Trim());
        Assert.Contains("btn-outline-secondary", button.ClassList);
        Assert.Null(page.Find($"#action-{s_waitingLineId:N}").QuerySelector("button"));
        Assert.Contains("Waiting", page.Find($"#action-{s_waitingLineId:N}").TextContent, StringComparison.Ordinal);
        AngleSharp.Dom.IElement blocked = page.Find($"#action-{s_blockedLineId:N}");
        Assert.Null(blocked.QuerySelector("button"));
        Assert.Contains("Blocked", blocked.TextContent, StringComparison.Ordinal);
        AngleSharp.Dom.IElement last = page.Find($"#action-{s_lastLineId:N}");
        Assert.Null(last.QuerySelector("button"));
        AngleSharp.Dom.IElement link = last.QuerySelector("a.dash-complete-batch")!;
        Assert.Equal("Complete batch", link.TextContent);
        Assert.Equal($"workshop?line={s_lastLineId:D}", link.GetAttribute("href"));
        Assert.DoesNotContain("cost", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Dashboard_Advance_ShowsTheNewStageAtOnceAnnouncesItAndReloadsOnlyTheBoardAsync()
    {
        IRenderedComponent<Home> page = await RenderAsync();
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _production.BoardGate = gate;

        page.Find($"#action-{s_readyLineId:N} button").Click();

        // The board read is still pending, so what shows is the patched in-memory board.
        await page.WaitForAssertionAsync(
            () => Assert.Contains("Complete batch", page.Find($"#action-{s_readyLineId:N}").TextContent, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        Assert.Contains("Dry", page.Find($"#action-{s_readyLineId:N}").TextContent, StringComparison.Ordinal);
        Assert.Equal("Advanced 4 units of Plank Board to Dry.", page.Find("#dash-advance-status").TextContent);
        Assert.Equal("status", page.Find("#dash-advance-status").GetAttribute("role"));
        Assert.Equal("polite", page.Find("#dash-advance-status").GetAttribute("aria-live"));
        Assert.Contains("visually-hidden", page.Find("#dash-advance-status").ClassList);
        Assert.Contains("Advanced 4 units of Plank Board to Dry.", page.Find("#dash-advanced").TextContent, StringComparison.Ordinal);
        AdvanceRequest request = Assert.Single(_advance.Requests);
        Assert.Equal(("etag-ready", "key-1", s_dry), (request.Line.ETag, request.IdempotencyKey, request.Line.NextStageId));

        gate.SetResult();
        await page.WaitForAssertionAsync(() => Assert.Equal(2, _production.BatchListCalls), TimeSpan.FromSeconds(5));
        Assert.Equal(1, _dashboard.DashboardCalls);
        Assert.Equal(1, _dashboard.OrderCalls);
        await page.WaitForAssertionAsync(() => Assert.Equal("false", page.Find(".dashboard").GetAttribute("aria-busy")), TimeSpan.FromSeconds(5));
        page.Find("#dash-advanced .btn-close").Click();
        await page.WaitForAssertionAsync(() => Assert.Empty(page.FindAll("#dash-advanced")), TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("cost", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Dashboard_AdvanceThenBoardReloadFails_KeepsThePatchedBoardAndReportsProductionAsync()
    {
        IRenderedComponent<Home> page = await RenderAsync();
        _production.FailBoard = true;

        page.Find($"#action-{s_readyLineId:N} button").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("Production could not be refreshed", page.Find("#dash-stale").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Contains("Complete batch", page.Find($"#action-{s_readyLineId:N}").TextContent, StringComparison.Ordinal);
        Assert.Equal(1, _dashboard.DashboardCalls);
    }

    [Fact]
    public async Task Dashboard_AdvanceConnectivityLoss_ShowsTheReasonAndTryAgainReusesTheKeyAsync()
    {
        IRenderedComponent<Home> page = await RenderAsync();
        _advance.Outcomes.Enqueue(new AdvanceOutcome(null, AdvanceFailure.Connectivity, Error(ApiErrorKind.Connectivity)));

        page.Find($"#action-{s_readyLineId:N} button").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("nothing is queued", page.Find($"#action-{s_readyLineId:N}").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Empty(page.FindAll("#dash-advanced"));
        page.FindAll($"#action-{s_readyLineId:N} button").First(button => button.TextContent.Trim() == "Try again").Click();

        await page.WaitForAssertionAsync(() => Assert.Equal(2, _advance.Requests.Count), TimeSpan.FromSeconds(5));
        Assert.Equal(["key-1", "key-1"], _advance.Requests.Select(request => request.IdempotencyKey));
        await page.WaitForAssertionAsync(() => Assert.NotNull(page.Find("#dash-advanced")), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Dashboard_AdvanceStale_OffersRefreshThatReloadsOnlyTheBoardAsync()
    {
        IRenderedComponent<Home> page = await RenderAsync();
        _advance.Outcomes.Enqueue(new AdvanceOutcome(null, AdvanceFailure.Stale, Error(ApiErrorKind.StaleVersion)));
        page.Find($"#action-{s_readyLineId:N} button").Click();
        await page.WaitForAssertionAsync(() => Assert.Contains("changed by someone else", page.Find($"#action-{s_readyLineId:N}").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));

        page.FindAll($"#action-{s_readyLineId:N} button").First(button => button.TextContent.Trim() == "Refresh").Click();

        await page.WaitForAssertionAsync(() => Assert.Equal(2, _production.BatchListCalls), TimeSpan.FromSeconds(5));
        Assert.Equal(1, _dashboard.DashboardCalls);
        Assert.Equal(1, _dashboard.OrderCalls);
        Assert.Single(_advance.Requests);
    }

    private static ApiError Error(ApiErrorKind kind) => new(kind, StatusCode: null, ErrorCode: null, "t", Detail: null, CorrelationId: null);

    private async Task<IRenderedComponent<Home>> RenderAsync()
    {
        var session = new AuthSession(new FakeAuth());
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);
        IRenderedComponent<Home> page = _context.Render<Home>();
        Assert.Equal(1, _dashboard.DashboardCalls);
        return page;
    }

    private static ProductionBatchLineResponse Line(Guid id, Guid stage, int quantity, DateTimeOffset? wait = null) => new()
    {
        LineId = id,
        VariantId = s_variantId,
        PlannedQuantity = quantity,
        CurrentStageId = stage,
        WaitUntilUtc = wait,
        ETag = id == s_readyLineId ? "etag-ready" : "etag-" + id.ToString("N"),
    };

    private static ProductionBatchDetailResponse SampleBatch() => new()
    {
        BatchId = s_batchId,
        WorkflowId = s_workflowId,
        Status = "Planned",
        Priority = 1,
        TargetDate = new DateOnly(2026, 3, 20),
        PlannedQuantity = 12,
        ETag = "etag-batch",
        Lines =
        [
            Line(s_readyLineId, s_cut, 4),
            Line(s_waitingLineId, s_cut, 2, s_now.AddHours(2)),
            Line(s_blockedLineId, s_removedStage, 3),
            Line(s_lastLineId, s_dry, 3),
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

    // Advances succeed by default and move the line to the next stage on the fake server, so a reload shows the truth.
    private sealed class FakeLineAdvance(FakeProduction production) : ILineAdvanceService
    {
        public Queue<AdvanceOutcome> Outcomes { get; } = new();

        public List<AdvanceRequest> Requests { get; } = [];

        public Task<AdvanceOutcome> AdvanceAsync(AdvanceRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (Outcomes.Count > 0)
            {
                return Task.FromResult(Outcomes.Dequeue());
            }

            Guid next = request.Line.NextStageId!.Value;
            production.MoveLine(request.Line.LineId, next);
            return Task.FromResult(new AdvanceOutcome(
                new LineProgressResponse { LineId = request.Line.LineId, CurrentStageId = next, ETag = "new-etag" },
                AdvanceFailure.None,
                null));
        }
    }

    private sealed class FakeDashboard : IDashboardApiClient
    {
        public int DashboardCalls { get; private set; }

        public int OrderCalls { get; private set; }

        public Task<ApiResult<DashboardResponse>> GetDashboardAsync(CancellationToken cancellationToken = default)
        {
            DashboardCalls++;
            return Task.FromResult(ApiResult.Success(new DashboardResponse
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
        }

        public Task<ApiResult<IReadOnlyList<OrderDeadlineResponse>>> ListOrderDeadlinesAsync(CancellationToken cancellationToken = default)
        {
            OrderCalls++;
            return Task.FromResult(ApiResult.Success<IReadOnlyList<OrderDeadlineResponse>>([]));
        }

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
                    new VariantResponse
                    {
                        VariantId = s_variantId,
                        ProductId = s_productId,
                        Sku = "SKU-1",
                        Name = "Plank",
                        TrackingMode = "Quantity",
                        UnitOfMeasure = "each",
                        Currency = "USD",
                        IsActive = true,
                        ETag = "v",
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
                    new ProductResponse { ProductId = s_productId, Name = "Plank Board", PublicationState = "Draft", IsActive = true, ETag = "p", CreatedAt = s_now, UpdatedAt = s_now },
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

        public Task<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> ListWoodSpeciesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeProduction : IProductionApiClient
    {
        private ProductionBatchDetailResponse _detail = SampleBatch();

        public int BatchListCalls { get; private set; }

        public TaskCompletionSource? BoardGate { get; set; }

        public bool FailBoard { get; set; }

        public void MoveLine(Guid lineId, Guid stageId) =>
            _detail = _detail with { Lines = [.. _detail.Lines.Select(line => line.LineId == lineId ? line with { CurrentStageId = stageId, ETag = "new-etag" } : line)] };

        public async Task<ApiResult<PagedResponse<ProductionBatchResponse>>> ListBatchesAsync(ProductionBatchListQuery query, CancellationToken cancellationToken = default)
        {
            BatchListCalls++;
            if (BatchListCalls > 1 && BoardGate is { } gate)
            {
                await gate.Task;
            }

            if (BatchListCalls > 1 && FailBoard)
            {
                return ApiResult.Failure<PagedResponse<ProductionBatchResponse>>(Error(ApiErrorKind.Connectivity));
            }

            return ApiResult.Success(new PagedResponse<ProductionBatchResponse> { Items = [_detail], TotalCount = 1, PageNumber = 1, PageSize = 200 });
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

        public Task<ApiResult<ProductionBatchDetailResponse>> GetBatchAsync(Guid batchId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(_detail));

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
