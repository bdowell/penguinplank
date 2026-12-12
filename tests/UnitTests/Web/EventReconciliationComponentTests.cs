using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Markets;
using PenguinPlank.Web.Pages.Markets;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component and logic tests for the Event ending count, variance resolution, and close views
/// (requirements 12.2 to 12.9, 16.4, 16.8, and 16.9).
/// </summary>
public sealed class EventReconciliationComponentTests : IDisposable
{
    private static readonly Guid s_eventId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid s_plankId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid s_mugId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid s_pieceId = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private readonly BunitContext _context = new();
    private readonly FakeReconciliationApi _reconciliation = new();
    private readonly FakeMarketsApi _markets = new();

    public EventReconciliationComponentTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddSingleton<IReconciliationApiClient>(_reconciliation);
        _context.Services.AddSingleton<IMarketsApiClient>(_markets);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
        _context.Services.AddSingleton<AuthSession>();
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Page_ShowsExpectedCountedVarianceAndRemainingStockWithoutCostFieldsAsync()
    {
        IRenderedComponent<EventReconciliation> page = RenderPage("Staff");
        await WaitForTextAsync(page, "Plank");

        IElement plank = page.Find("ul[aria-label='Per-variant reconciliation'] li:nth-child(1) article");
        Assert.Contains("Missing 2", plank.TextContent, StringComparison.Ordinal);
        Assert.Equal("Missing 2", plank.QuerySelector(".reconciliation-variance")!.TextContent.Trim());
        Assert.Contains(
            "Not counted yet",
            page.Find("ul[aria-label='Per-variant reconciliation'] li:nth-child(2) article").TextContent,
            StringComparison.Ordinal);
        Assert.Equal(["Plank: 3", "Mug: 4"], page.FindAll("ul[aria-label='Remaining stock'] li").Select(li => li.TextContent.Trim()));
        Assert.Empty(page.FindAll(".reconciliation-screen table"));
        Assert.DoesNotContain("cost", page.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("profit", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Page_Cards_HaveAccessibleNamesAndLabelledInputsAsync()
    {
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Plank");

        foreach (IElement card in page.FindAll(".reconciliation-card"))
        {
            Assert.False(string.IsNullOrWhiteSpace(page.Find("#" + card.GetAttribute("aria-labelledby")!).TextContent));
        }

        foreach (IElement field in page.FindAll(".reconciliation-card input, .reconciliation-card textarea"))
        {
            Assert.NotEmpty(page.FindAll($"label[for='{field.Id}']"));
        }
    }

    [Fact]
    public async Task Page_Owner_OffersNoNewEventButtonAsync()
    {
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Plank");

        Assert.Empty(page.FindAll("#new-event"));
    }

    [Fact]
    public async Task RecordCount_SendsCountWithKeyAndShowsRefreshedStateAsync()
    {
        IRenderedComponent<EventReconciliation> page = RenderPage("Staff");
        await WaitForTextAsync(page, "Mug");
        _reconciliation.CommandResult = ApiResult.Success(Response(mugCounted: 4));

        page.Find($"#rc-count-{s_mugId}").Change("4");
        page.Find("form[aria-label='Ending count for Mug']").Submit();

        await WaitForTextAsync(page, "Count recorded for Mug.");
        FakeCall call = Assert.Single(_reconciliation.Calls);
        Assert.Equal("count", call.Name);
        Assert.Equal("key-1", call.Key);
        Assert.Equal(s_mugId, call.Count!.VariantId);
        Assert.Equal(4, call.Count.CountedQuantity);
        Assert.Contains("Count matches", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecordCount_NegativeNumber_ShowsProblemAndSendsNothingAsync()
    {
        IRenderedComponent<EventReconciliation> page = RenderPage("Staff");
        await WaitForTextAsync(page, "Mug");

        page.Find($"#rc-count-{s_mugId}").Change("-3");
        page.Find("form[aria-label='Ending count for Mug']").Submit();

        await WaitForTextAsync(page, "Enter the counted quantity as a whole number");
        Assert.Empty(_reconciliation.Calls);
    }

    [Fact]
    public async Task RecordCount_ConnectivityLoss_ShowsUnsavedAndRetryReusesKeyAsync()
    {
        IRenderedComponent<EventReconciliation> page = RenderPage("Staff");
        await WaitForTextAsync(page, "Mug");
        _reconciliation.CommandResult = ApiResult.Failure<EventReconciliationResponse>(Error(ApiErrorKind.Connectivity));

        page.Find($"#rc-count-{s_mugId}").Change("4");
        page.Find("form[aria-label='Ending count for Mug']").Submit();
        await WaitForTextAsync(page, "nothing is queued");

        _reconciliation.CommandResult = ApiResult.Success(Response(mugCounted: 4));
        Button(page, "Try again").Click();
        await WaitForTextAsync(page, "Count recorded for Mug.");

        Assert.Equal(["key-1", "key-1"], _reconciliation.Calls.Select(c => c.Key));
    }

    [Fact]
    public async Task Resolve_StaffSession_OffersNoResolutionControlAndCloseIsDisabledAsync()
    {
        IRenderedComponent<EventReconciliation> page = RenderPage("Staff");
        await WaitForTextAsync(page, "Plank");

        Assert.Empty(page.FindAll("form[aria-label^='Resolve variance']"));
        Assert.Contains("An Owner must resolve each with a reason", page.Markup, StringComparison.Ordinal);
        Assert.True(Button(page, "Close event").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Resolve_OwnerWithBlankReason_ShowsProblemAndSendsNothingAsync()
    {
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Plank");

        page.Find($"#rc-reason-{s_plankId}").Change("   ");
        page.Find("form[aria-label='Resolve variance for Plank']").Submit();

        await WaitForTextAsync(page, "A reason is required to resolve a variance.");
        Assert.Empty(_reconciliation.Calls);
    }

    [Fact]
    public async Task Resolve_OwnerWithReason_SendsResolutionAndRetryAfterFailureReusesKeyAsync()
    {
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Plank");
        _reconciliation.CommandResult = ApiResult.Failure<EventReconciliationResponse>(Error(ApiErrorKind.Server));

        page.Find($"#rc-reason-{s_plankId}").Change("Two planks sold at the table, not rung up");
        page.Find("form[aria-label='Resolve variance for Plank']").Submit();
        await WaitForTextAsync(page, "may not be saved");

        _reconciliation.CommandResult = ApiResult.Success(Response(plankResolved: true));
        Button(page, "Try again").Click();
        await WaitForTextAsync(page, "Variance resolved for Plank.");

        Assert.Equal(["key-1", "key-1"], _reconciliation.Calls.Select(c => c.Key));
        Assert.All(_reconciliation.Calls, c => Assert.Equal("resolve", c.Name));
        ResolveVarianceContract request = _reconciliation.Calls[0].Resolve!;
        Assert.Equal(s_plankId, request.VariantId);
        Assert.Equal("Two planks sold at the table, not rung up", request.Reason);
        Assert.Contains("resolved by an Owner", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resolve_SerializedVariant_RequiresPieceChoiceAsync()
    {
        _reconciliation.Current = Response(plankSerialized: true);
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Plank");

        page.Find($"#rc-reason-{s_plankId}").Change("Piece missing");
        page.Find("form[aria-label='Resolve variance for Plank']").Submit();
        await WaitForTextAsync(page, "Choose the piece this correction applies to.");
        Assert.Empty(_reconciliation.Calls);

        _reconciliation.CommandResult = ApiResult.Success(Response(plankResolved: true));
        page.Find($"#rc-piece-{s_plankId}").Change(s_pieceId.ToString());
        page.Find("form[aria-label='Resolve variance for Plank']").Submit();
        await WaitForTextAsync(page, "Variance resolved for Plank.");

        Assert.Equal(s_pieceId, _reconciliation.Calls.Single().Resolve!.PieceId);
    }

    [Fact]
    public async Task Close_ExplainsUncountedAndUnresolvedVariantsAndDisablesButtonAsync()
    {
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Plank");

        string blockers = page.Find("ul[aria-label='Why this event cannot close yet']").TextContent;
        Assert.Contains("Enter an ending count for: Mug.", blockers, StringComparison.Ordinal);
        Assert.Contains("Variance unresolved for: Plank.", blockers, StringComparison.Ordinal);
        Assert.True(Button(page, "Close event").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Close_OwnerWhenReady_ClosesWithKeyAndBecomesReadOnlyAsync()
    {
        _reconciliation.Current = Response(plankResolved: true, mugCounted: 4, canClose: true);
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Plank");
        _reconciliation.CommandResult = ApiResult.Success(Response(status: "Closed", plankResolved: true, mugCounted: 4));

        Button(page, "Close event").Click();

        await WaitForTextAsync(page, "Event closed. Remaining stock was left where it is.");
        Assert.Equal("close", Assert.Single(_reconciliation.Calls).Name);
        Assert.Equal("key-1", _reconciliation.Calls[0].Key);
        Assert.Empty(page.FindAll("form"));
        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Trim() == "Close event");
        Assert.Contains("read-only", page.Markup, StringComparison.Ordinal);
        Assert.Equal(2, page.FindAll("ul[aria-label='Remaining stock'] li").Count);
    }

    [Fact]
    public async Task Close_ServerRejectsUnresolvedVariance_ShowsExplanationAndLeavesPageEditableAsync()
    {
        _reconciliation.Current = Response(plankResolved: true, mugCounted: 4, canClose: true);
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Plank");
        _reconciliation.CommandResult = ApiResult.Failure<EventReconciliationResponse>(
            new ApiError(ApiErrorKind.Conflict, 409, "VarianceUnresolved", "Conflict", "raw detail", null));

        Button(page, "Close event").Click();

        await WaitForTextAsync(page, "A variance is unresolved or a variant has not been counted");
        Assert.Contains("InProgress", page.Markup, StringComparison.Ordinal);
        Assert.NotEmpty(page.FindAll("form[aria-label='Ending count for Mug']"));
    }

    [Fact]
    public async Task Close_StaffWithVariance_IsDisabledWithOwnerMessageAsync()
    {
        _reconciliation.Current = Response(plankResolved: true, mugCounted: 4, canClose: true);
        IRenderedComponent<EventReconciliation> page = RenderPage("Staff");
        await WaitForTextAsync(page, "Plank");

        Assert.Contains("Only an Owner can close an event that has a variance.", page.Markup, StringComparison.Ordinal);
        Assert.True(Button(page, "Close event").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Close_StaffWithoutVariance_CanCloseAsync()
    {
        _reconciliation.Current = Response(plankCounted: 5, mugCounted: 4, canClose: true);
        IRenderedComponent<EventReconciliation> page = RenderPage("Staff");
        await WaitForTextAsync(page, "Plank");

        Assert.False(Button(page, "Close event").HasAttribute("disabled"));
    }

    [Fact]
    public async Task ClosedEvent_IsReadOnlyShowsResolutionReasonAndRemainingStockAsync()
    {
        _reconciliation.Current = Response(status: "Closed", plankResolved: true, mugCounted: 4);
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Plank");

        Assert.Empty(page.FindAll("form"));
        Assert.Empty(page.FindAll("textarea"));
        Assert.Contains("Reason: Two planks sold off-register", page.Markup, StringComparison.Ordinal);
        Assert.Contains("This event is closed. No further changes are possible.", page.Markup, StringComparison.Ordinal);
        Assert.Equal(2, page.FindAll("ul[aria-label='Remaining stock'] li").Count);
    }

    [Fact]
    public async Task ReturnStock_SendsReturnWithKeyAndReloadsRemainingStockAsync()
    {
        IRenderedComponent<EventReconciliation> page = RenderPage("Staff");
        await WaitForTextAsync(page, "Return to workshop");

        page.Find($"#return-qty-{s_mugId}").Change("2");
        page.Find("form[aria-label='Return stock to the workshop']").Submit();

        await WaitForTextAsync(page, "Stock returned to the workshop.");
        ReturnCall call = Assert.Single(_markets.ReturnCalls);
        Assert.Equal("key-1", call.Key);
        Assert.Equal(s_mugId, call.Request.Lines!.Single().VariantId);
        Assert.Equal(2, call.Request.Lines!.Single().Quantity);
    }

    [Fact]
    public async Task Page_LoadFailure_ShowsRetryAndRecoversAsync()
    {
        _reconciliation.GetResult = ApiResult.Failure<EventReconciliationResponse>(Error(ApiErrorKind.Connectivity));
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Could not reach the server");

        _reconciliation.GetResult = null;
        Button(page, "Try again").Click();

        await WaitForTextAsync(page, "Plank");
    }

    [Theory]
    [InlineData(null, "Not counted")]
    [InlineData(0, "0")]
    [InlineData(3, "+3")]
    [InlineData(-2, "-2")]
    public void FormatVariance_ShowsSignedValue(int? variance, string expected) =>
        Assert.Equal(expected, ReconciliationView.FormatVariance(variance));

    [Theory]
    [InlineData("4", 4)]
    [InlineData(" 0 ", 0)]
    [InlineData("-1", null)]
    [InlineData("2.5", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseCount_AcceptsOnlyWholeNonNegativeNumbers(string? text, int? expected) =>
        Assert.Equal(expected, ReconciliationView.ParseCount(text));

    [Fact]
    public void GetCloseGuidance_OwnerWithResolvedVarianceAndServerReady_CanSubmit()
    {
        CloseGuidance guidance = ReconciliationView.GetCloseGuidance(Response(plankResolved: true, mugCounted: 4, canClose: true), isOwner: true);

        Assert.True(guidance.CanSubmit);
        Assert.Empty(guidance.Messages);
    }

    [Fact]
    public void GetCloseGuidance_ClosedEvent_CannotSubmit() =>
        Assert.False(ReconciliationView.GetCloseGuidance(Response(status: "Closed", plankCounted: 5, mugCounted: 4, canClose: true), isOwner: true).CanSubmit);

    private static EventReconciliationResponse Response(
        string status = "InProgress",
        int? plankCounted = 3,
        bool plankResolved = false,
        bool plankSerialized = false,
        int? mugCounted = null,
        bool canClose = false)
    {
        int? plankVariance = plankCounted - 5;
        int? mugVariance = mugCounted - 4;
        return new EventReconciliationResponse
        {
            EventId = s_eventId,
            Status = status,
            CanClose = canClose,
            Lines =
            [
                new EventReconciliationLineResponse
                {
                    VariantId = s_plankId,
                    Label = "Plank",
                    OpeningQuantity = 6,
                    Receipts = 0,
                    TransfersIn = 0,
                    RestockedReturns = 0,
                    Sales = -1,
                    TransfersOut = 0,
                    Donations = 0,
                    Damage = 0,
                    Corrections = 0,
                    ExpectedEndingQuantity = 5,
                    CountedQuantity = plankCounted,
                    Variance = plankVariance,
                    IsResolved = plankResolved,
                    RequiresCount = plankCounted is null,
                    ResolutionReason = plankResolved ? "Two planks sold off-register" : null,
                },
                new EventReconciliationLineResponse
                {
                    VariantId = s_mugId,
                    Label = "Mug",
                    OpeningQuantity = 4,
                    Receipts = 0,
                    TransfersIn = 0,
                    RestockedReturns = 0,
                    Sales = 0,
                    TransfersOut = 0,
                    Donations = 0,
                    Damage = 0,
                    Corrections = 0,
                    ExpectedEndingQuantity = 4,
                    CountedQuantity = mugCounted,
                    Variance = mugVariance,
                    IsResolved = false,
                    RequiresCount = mugCounted is null,
                },
            ],
            RemainingStock =
            [
                new EventRemainingStockResponse
                {
                    VariantId = s_plankId,
                    Label = "Plank",
                    Quantity = 3,
                    PieceIds = plankSerialized ? [s_pieceId] : [],
                },
                new EventRemainingStockResponse { VariantId = s_mugId, Label = "Mug", Quantity = 4, PieceIds = [] },
            ],
        };
    }

    private static IElement Button(IRenderedComponent<IComponent> page, string label) =>
        page.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == label)
            ?? throw new ElementNotFoundException($"button '{label}'");

    private static async Task WaitForTextAsync(IRenderedComponent<IComponent> page, string text) =>
        await page.WaitForAssertionAsync(
            () => Assert.Contains(text, page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

    private static ApiError Error(ApiErrorKind kind) => new(kind, null, null, "title", null, null);

    private IRenderedComponent<EventReconciliation> RenderPage(string role)
    {
        var auth = new FakeAuthApi(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "a@example.com", Role = role }));
        _context.Services.AddSingleton<IAuthApiClient>(auth);
        return _context.Render<EventReconciliation>(p => p.Add(x => x.EventId, s_eventId));
    }

    private sealed record FakeCall(string Name, string? Key, EventCountContract? Count, ResolveVarianceContract? Resolve);

    private sealed record ReturnCall(ReturnStockContract Request, string? Key);

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed class FakeAuthApi(ApiResult<CurrentActorResponse> me) : IAuthApiClient
    {
        public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(me);
    }

    private sealed class FakeReconciliationApi : IReconciliationApiClient
    {
        public EventReconciliationResponse Current { get; set; } = Response();

        public ApiResult<EventReconciliationResponse>? GetResult { get; set; }

        public ApiResult<EventReconciliationResponse>? CommandResult { get; set; }

        public List<FakeCall> Calls { get; } = [];

        public Task<ApiResult<EventReconciliationResponse>> GetReconciliationAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(GetResult ?? ApiResult.Success(Current));

        public Task<ApiResult<EventReconciliationResponse>> RecordCountAsync(Guid eventId, EventCountContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            Calls.Add(new FakeCall("count", idempotencyKey, request, null));
            return Task.FromResult(CommandResult ?? ApiResult.Success(Current));
        }

        public Task<ApiResult<EventReconciliationResponse>> ResolveVarianceAsync(Guid eventId, ResolveVarianceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            Calls.Add(new FakeCall("resolve", idempotencyKey, null, request));
            return Task.FromResult(CommandResult ?? ApiResult.Success(Current));
        }

        public Task<ApiResult<EventReconciliationResponse>> CloseEventAsync(Guid eventId, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            Calls.Add(new FakeCall("close", idempotencyKey, null, null));
            return Task.FromResult(CommandResult ?? ApiResult.Success(Current));
        }
    }

    private sealed class FakeMarketsApi : IMarketsApiClient
    {
        public List<ReturnCall> ReturnCalls { get; } = [];

        public Task<ApiResult<EventResponse>> GetEventAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new EventResponse
            {
                EventId = s_eventId,
                Name = "Spring Market",
                Timezone = "America/Chicago",
                Start = new DateTime(2026, 5, 2, 9, 0, 0, DateTimeKind.Unspecified),
                End = new DateTime(2026, 5, 2, 17, 0, 0, DateTimeKind.Unspecified),
                Status = "InProgress",
                PublicationState = "Draft",
                LocationId = Guid.NewGuid(),
                CreatedAtUtc = DateTimeOffset.UnixEpoch,
                ETag = "v1",
            }));

        public Task<ApiResult<StockTransferResponse>> ReturnEventStockAsync(Guid eventId, ReturnStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            ReturnCalls.Add(new ReturnCall(request, idempotencyKey));
            return Task.FromResult(ApiResult.Success(new StockTransferResponse { MovementId = Guid.NewGuid() }));
        }

        public Task<ApiResult<PagedResponse<EventResponse>>> ListEventsAsync(EventListQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateEventAsync(EventContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> UpdateEventAsync(Guid eventId, EventContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> ChangeEventStatusAsync(Guid eventId, ChangeEventStatusContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CancelEventResponse>> CancelEventAsync(Guid eventId, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<PagedResponse<PackingTemplateResponse>>> ListPackingTemplatesAsync(PagingOptions? paging = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<PackingTemplateResponse>> GetPackingTemplateAsync(Guid templateId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreatePackingTemplateAsync(PackingTemplateContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<EventPackingItemsResponse>> GetPackingItemsAsync(Guid eventId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<PackingPlanCreatedResponse>> CreatePackingPlanAsync(Guid eventId, CreatePackingPlanContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<EventAllocationsResponse>> GetAllocationsAsync(Guid eventId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<AllocationCreatedResponse>> CreateAllocationAsync(Guid eventId, CreateAllocationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> ReleaseAllocationAsync(Guid allocationId, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<StockTransferResponse>> PackItemAsync(Guid packingItemId, PackItemContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> CheckPackingItemAsync(Guid packingItemId, CheckPackingItemContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<PackingListResponse>> GetPackingListAsync(Guid eventId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
