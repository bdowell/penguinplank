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

    private readonly BunitContext _context = new();
    private readonly FakeProductionApi _production = new();
    private readonly FakeDashboardApi _dashboard = new();

    public WorkshopDashboardComponentTests()
    {
        _context.Services.AddSingleton<IProductionApiClient>(_production);
        _context.Services.AddSingleton<IDashboardApiClient>(_dashboard);
        _context.Services.AddSingleton<ICatalogApiClient>(new FakeCatalogApiClient());
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
        _context.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(s_now));
        _context.Services.AddScoped<WorkshopBoardLoader>();
    }

    public void Dispose() => _context.Dispose();

    // ---- Dashboard ----

    [Fact]
    public async Task Dashboard_Loaded_ShowsPanelsWithLinksToResolvingRecordsAsync()
    {
        await SignInAsync("Staff");
        _dashboard.Result = ApiResult.Success(SampleDashboard());

        IRenderedComponent<Home> page = _context.Render<Home>();

        Assert.Equal(
            ["Next markets", "Production deadlines", "Blocked stages", "Shortages", "Missing equipment", "Unpacked consumables"],
            page.FindAll("section.card h2").Select(heading => heading.TextContent));
        Assert.Contains(page.FindAll("a"), a => a.GetAttribute("href") == $"events/{s_eventId}" && a.TextContent == "Spring Market");
        Assert.Contains(page.FindAll("a"), a => a.GetAttribute("href") == $"workshop?batch={s_batchId}");
        Assert.Contains(page.FindAll("a"), a => a.GetAttribute("href") == $"events/{s_eventId}/packing" && a.TextContent == "Oil");
        Assert.Contains("Overdue", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Due before next market", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Short by 3", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Advance to Dry when the wait ends.", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dashboard_ConnectivityLoss_ShowsAlertAndRetryLoadsAsync()
    {
        await SignInAsync("Staff");
        _dashboard.Result = ApiResult.Failure<DashboardResponse>(Error(ApiErrorKind.Connectivity));
        IRenderedComponent<Home> page = _context.Render<Home>();
        Assert.Contains("Could not reach the server", page.Find("div[role='alert']").TextContent, StringComparison.Ordinal);

        _dashboard.Result = ApiResult.Success(SampleDashboard());
        FindButton(page, "Try again").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("Spring Market", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    // ---- Workshop board ----

    [Fact]
    public async Task Workshop_Loaded_GroupsLinesByStageAndShowsWaitAndFlagsAsync()
    {
        await SignInAsync("Staff");

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        Assert.Equal(["Cut (1)", "Dry (1)"], page.FindAll("section.card h3").Select(heading => heading.TextContent));
        Assert.Contains("Waiting, 2 h 0 min remaining.", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Overdue", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Blocked by wait", page.Markup, StringComparison.Ordinal);
        Assert.Contains("SKU-1 Plank", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Workshop_Loaded_SummarizesProductionAsOneSwimLanePerWorkflowAsync()
    {
        await SignInAsync("Staff");

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        AngleSharp.Dom.IElement lane = page.Find($"#lane-{s_workflowId:N}");
        Assert.Contains("6 units", lane.QuerySelector("h3")!.TextContent, StringComparison.Ordinal);
        AngleSharp.Dom.IElement[] stages = [.. lane.QuerySelectorAll(".swim-stage")];
        Assert.Equal(["Cut", "Dry"], stages.Select(stage => stage.GetAttribute("data-stage")));
        Assert.Contains("SKU-1 Plank ×4", stages[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("Waiting", stages[1].TextContent, StringComparison.Ordinal);
        Assert.Equal($"workshop#line-{s_readyLineId:N}", stages[0].QuerySelector("a.swim-chip")!.GetAttribute("href"));
    }

    [Fact]
    public async Task Workshop_Staff_HidesOwnerControlsAndDisablesAdvanceWhileWaitingAsync()
    {
        await SignInAsync("Staff");
        _production.Detail = SampleBatch(waitingStage: s_cut);

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Contains("Correct stage", StringComparison.Ordinal));
        Assert.DoesNotContain("New batch", page.Markup, StringComparison.Ordinal);
        IElement advance = page.FindAll("button").First(b => b.GetAttribute("aria-label")?.StartsWith("Advance", StringComparison.Ordinal) == true);
        Assert.True(advance.HasAttribute("disabled"));
    }

    [Fact]
    public async Task Workshop_Owner_ShowsCorrectionAndNewBatchControlsAsync()
    {
        await SignInAsync("Owner");

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        Assert.Contains(page.FindAll("button"), b => b.TextContent.Contains("Correct stage", StringComparison.Ordinal));
        Assert.Contains("New batch", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Workshop_Advance_SendsNextStageWithETagAndKeyThenReloadsAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.TransitionResults.Enqueue(ApiResult.Success(new LineProgressResponse { LineId = s_readyLineId, CurrentStageId = s_dry, ETag = "new" }));

        page.Find("button[aria-label='Advance SKU-1 Plank to Dry']").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("Advanced SKU-1 Plank to Dry.", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        TransitionCall call = Assert.Single(_production.Transitions);
        Assert.Equal(s_readyLineId, call.LineId);
        Assert.Equal(s_dry, call.Request.TargetStageId);
        Assert.Equal("etag-ready", call.ETag);
        Assert.Equal("key-1", call.Key);
        Assert.Equal(2, _production.BatchListCalls);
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
        FindButton(page, "Refresh board").Click();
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
    public async Task Workshop_OwnerAdvanceDuringWait_RequiresReasonThenSendsOverrideAsync()
    {
        await SignInAsync("Owner");
        _production.Detail = SampleBatch(waitingStage: s_cut);
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.TransitionResults.Enqueue(ApiResult.Success(new LineProgressResponse { LineId = s_readyLineId, CurrentStageId = s_dry, ETag = "new" }));
        string id = $"line-{s_readyLineId:N}";

        page.Find($"#{id} button[aria-label='Advance SKU-1 Plank to Dry']").Click();
        page.Find($"#{id} form").Submit();
        Assert.Contains("reason for overriding the wait period", page.Markup, StringComparison.Ordinal);
        Assert.Empty(_production.Transitions);

        page.Find($"#{id}-override").Input("Wood is dry early");
        page.Find($"#{id} form").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Transitions), TimeSpan.FromSeconds(5));
        Assert.Equal("Wood is dry early", _production.Transitions[0].Request.WaitOverrideReason);
    }

    [Fact]
    public async Task Workshop_Split_InvalidTotalSendsNothingAndValidTotalSendsQuantitiesAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.SplitResults.Enqueue(ApiResult.Success(new SplitLineResponse { ParentLineId = s_readyLineId, ParentETag = "p" }));
        string id = $"line-{s_readyLineId:N}";

        page.Find($"#{id} button[aria-label='Split SKU-1 Plank into sublots']").Click();
        page.Find($"#{id}-split").Input("1,1");
        page.Find($"#{id} form").Submit();
        Assert.Contains("add up to 2", page.Markup, StringComparison.Ordinal);
        Assert.Empty(_production.Splits);

        page.Find($"#{id}-split").Input("3,1");
        page.Find($"#{id} form").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Splits), TimeSpan.FromSeconds(5));
        Assert.Equal([3, 1], _production.Splits[0].Request.Quantities!.Select(q => q!.Value));
    }

    [Fact]
    public async Task Workshop_OwnerCorrection_SendsTargetStageAndReasonAsync()
    {
        await SignInAsync("Owner");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.CorrectionResults.Enqueue(ApiResult.Success(new LineProgressResponse { LineId = s_readyLineId, CurrentStageId = s_dry, ETag = "new" }));
        string id = $"line-{s_readyLineId:N}";

        page.Find($"#{id} button[aria-label='Correct the stage of SKU-1 Plank']").Click();
        page.Find($"#{id}-target").Change(s_dry.ToString());
        page.Find($"#{id}-reason").Input("Entered wrong stage");
        page.Find($"#{id} form").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Corrections), TimeSpan.FromSeconds(5));
        Assert.Equal(s_dry, _production.Corrections[0].Request.TargetStageId);
        Assert.Equal("Entered wrong stage", _production.Corrections[0].Request.Reason);
    }

    [Fact]
    public async Task Workshop_CompleteBatch_RejectsIncompleteDispositionsThenSendsContractAsync()
    {
        await SignInAsync("Staff");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.CompleteResults.Enqueue(ApiResult.Success(new CompleteBatchResponse { BatchId = s_batchId, Status = "Completed", AcceptedQuantity = 6 }));
        string panel = $"complete-{s_batchId:N}";

        page.Find("button[aria-controls='" + panel + "']").Click();
        page.Find($"#{panel}").Submit();
        Assert.Contains(page.FindAll("div[role='alert']"), alert => alert.TextContent.Contains("Fix these before completing", StringComparison.Ordinal));
        Assert.Empty(_production.Completions);

        page.Find($"#{panel}-{s_readyLineId:N}-accepted").Input("4");
        page.Find($"#{panel}-{s_waitingLineId:N}-accepted").Input("2");
        page.Find($"#{panel}").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Completions), TimeSpan.FromSeconds(5));
        Assert.Equal([4, 2], _production.Completions[0].Request.Lines!.Select(line => line!.Accepted!.Value));
        await page.WaitForAssertionAsync(() => Assert.Contains("Batch completed", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Workshop_OwnerCreateBatch_SendsContractAsync()
    {
        await SignInAsync("Owner");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
        _production.CreateResults.Enqueue(ApiResult.Success(new CreatedResource { Id = Guid.NewGuid() }));

        FindButton(page, "Create a batch").Click();
        page.Find("#batch-workflow").Change(s_workflowId.ToString());
        page.Find("#batch-line-1-variant").Change(s_variantId.ToString());
        page.Find("#batch-line-1-quantity").Input("8");
        page.Find("#batch-create-form").Submit();

        await page.WaitForAssertionAsync(() => Assert.Single(_production.Creations), TimeSpan.FromSeconds(5));
        Assert.Equal(s_workflowId, _production.Creations[0].Request.WorkflowId);
        Assert.Equal(8, _production.Creations[0].Request.Lines![0]!.Quantity);
        await page.WaitForAssertionAsync(() => Assert.Contains("Batch created.", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Workshop_Staff_DoesNotSeeCancelOrDeleteAsync()
    {
        await SignInAsync("Staff");
        _production.Detail = SampleBatch() with { CanDelete = true };

        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Trim() is "Cancel batch" or "Delete batch");
    }

    [Fact]
    public async Task Workshop_OwnerCancel_RequiresReasonThenSendsItWithTheBatchETagAsync()
    {
        await SignInAsync("Owner");
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();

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
        Assert.DoesNotContain(withProgress.FindAll("button"), b => b.TextContent.Trim() == "Delete batch");

        _production.Detail = SampleBatch() with { CanDelete = true };
        IRenderedComponent<WorkshopBoard> page = _context.Render<WorkshopBoard>();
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
        NextEvents =
        [
            new DashboardEventResponse { EventId = s_eventId, Name = "Spring Market", Venue = "Town Hall", Timezone = "UTC", StartInstant = s_now.AddDays(3), Status = "Planned", Link = "/api/v1/events/x" },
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

        public Task<ApiResult<DashboardResponse>> GetDashboardAsync(CancellationToken cancellationToken = default) => Task.FromResult(Result);

        public Task<ApiResult<PagedResponse<SearchResultResponse>>> SearchAsync(string text, PagingOptions? paging = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeCatalogApiClient : ICatalogApiClient
    {
        public Task<ApiResult<PagedResponse<VariantResponse>>> ListVariantsAsync(VariantListQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<VariantResponse>
            {
                Items =
                [
                    new VariantResponse
                    {
                        VariantId = s_variantId,
                        ProductId = Guid.NewGuid(),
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

        public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();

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
    }

    private sealed class FakeProductionApi : IProductionApiClient
    {
        public ProductionBatchDetailResponse Detail { get; set; } = SampleBatch();

        public int BatchListCalls { get; private set; }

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
                Items = [Detail],
                TotalCount = 1,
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
