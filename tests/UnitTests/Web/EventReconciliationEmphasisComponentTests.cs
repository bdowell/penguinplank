using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Markets;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for the colour and emphasis on the Event ending count page: the count summary strip, the variance
/// badges and the highlighted Expected, Counted and Variance block (requirements 2.1 to 2.5 and 6.2).
/// </summary>
public sealed class EventReconciliationEmphasisComponentTests : IDisposable
{
    private static readonly Guid s_eventId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000011");
    private static readonly Guid s_notCountedId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid s_missingId = Guid.Parse("cccccccc-0000-0000-0000-000000000002");
    private static readonly Guid s_surplusId = Guid.Parse("cccccccc-0000-0000-0000-000000000003");
    private static readonly Guid s_resolvedId = Guid.Parse("cccccccc-0000-0000-0000-000000000004");
    private static readonly Guid s_matchesId = Guid.Parse("cccccccc-0000-0000-0000-000000000005");
    private static readonly Guid s_secondNotCountedId = Guid.Parse("cccccccc-0000-0000-0000-000000000006");
    private readonly BunitContext _context = new();
    private readonly FakeReconciliationApi _reconciliation = new();

    public EventReconciliationEmphasisComponentTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddSingleton<IReconciliationApiClient>(_reconciliation);
        _context.Services.AddSingleton<IMarketsApiClient>(new FakeMarketsApi());
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new FixedKeys());
        _context.Services.AddSingleton<AuthSession>();
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Summary_MixedLines_ShowsEachCountInItsToneAsync()
    {
        _reconciliation.Current = Response(MixedLines());
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Missing item");

        IElement summary = page.Find("#reconciliation-summary");
        Assert.Equal("group", summary.GetAttribute("role"));
        Assert.Equal("Count summary", summary.GetAttribute("aria-label"));
        AssertBadge(page.Find("#reconciliation-summary-not-counted"), "2 not counted", "text-bg-warning");
        AssertBadge(page.Find("#reconciliation-summary-to-resolve"), "2 to resolve", "text-bg-danger");
        AssertBadge(page.Find("#reconciliation-summary-resolved"), "1 resolved", "text-bg-light");
        AssertBadge(page.Find("#reconciliation-summary-matches"), "1 match", "text-bg-success");
    }

    [Fact]
    public async Task Summary_ZeroCounts_UseNeutralToneAsync()
    {
        _reconciliation.Current = Response([Line(s_matchesId, "Matching item", expected: 4, counted: 4)]);
        IRenderedComponent<EventReconciliation> page = RenderPage("Staff");
        await WaitForTextAsync(page, "Matching item");

        AssertBadge(page.Find("#reconciliation-summary-not-counted"), "0 not counted", "text-bg-light");
        AssertBadge(page.Find("#reconciliation-summary-to-resolve"), "0 to resolve", "text-bg-light");
        AssertBadge(page.Find("#reconciliation-summary-resolved"), "0 resolved", "text-bg-light");
        AssertBadge(page.Find("#reconciliation-summary-matches"), "1 match", "text-bg-success");
    }

    [Theory]
    [InlineData("Missing item", "Missing 2", "text-bg-danger")]
    [InlineData("Surplus item", "Surplus 3", "text-bg-warning")]
    [InlineData("Matching item", "Matches", "text-bg-success")]
    [InlineData("Uncounted item", "Not counted", "text-bg-warning")]
    [InlineData("Resolved item", "-1 resolved", "text-bg-light")]
    public async Task VarianceBadge_EachLineState_ShowsTextAndToneAsync(string label, string text, string toneClass)
    {
        _reconciliation.Current = Response(MixedLines());
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, label);

        IElement badge = Card(page, label).QuerySelector(".reconciliation-key .reconciliation-variance .badge")!;
        AssertBadge(badge, text, toneClass);
    }

    [Fact]
    public async Task LineCard_KeyBlockIsHighlightedAndFlowRowsMutedAsync()
    {
        _reconciliation.Current = Response(MixedLines());
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Missing item");

        IElement card = Card(page, "Missing item");
        IElement key = card.QuerySelector("dl.reconciliation-key")!;
        Assert.True(key.ClassList.Contains("fs-5"));
        Assert.True(key.ClassList.Contains("fw-semibold"));
        Assert.Equal(["Expected", "Counted", "Variance"], key.QuerySelectorAll("dt").Select(dt => dt.TextContent.Trim()));

        IElement flow = card.QuerySelector("dl.reconciliation-flow")!;
        Assert.True(flow.ClassList.Contains("small"));
        Assert.True(flow.ClassList.Contains("text-body-secondary"));
        string[] flowTerms = [.. flow.QuerySelectorAll("dt").Select(dt => dt.TextContent.Trim())];
        Assert.Contains("Opening", flowTerms);
        Assert.Contains("Sales", flowTerms);
        Assert.DoesNotContain("Expected", flowTerms);
        Assert.DoesNotContain("Variance", flowTerms);
    }

    [Fact]
    public async Task LineCard_KeepsStateTextNotCountedValueAndResolutionBorderAsync()
    {
        _reconciliation.Current = Response(MixedLines());
        IRenderedComponent<EventReconciliation> page = RenderPage("Owner");
        await WaitForTextAsync(page, "Missing item");

        IElement missing = Card(page, "Missing item");
        Assert.Contains("Missing 2. An Owner must resolve this with a reason", missing.TextContent, StringComparison.Ordinal);
        Assert.True(missing.ClassList.Contains("border-danger"));
        Assert.False(Card(page, "Matching item").ClassList.Contains("border-danger"));
        Assert.Contains("Count matches", Card(page, "Matching item").TextContent, StringComparison.Ordinal);

        IElement uncounted = Card(page, "Uncounted item");
        Assert.Contains("Not counted yet", uncounted.TextContent, StringComparison.Ordinal);
        Assert.Equal("Not counted", uncounted.QuerySelectorAll(".reconciliation-key dd")[1].TextContent.Trim());
        Assert.NotNull(page.Find($"#rc-count-{s_missingId}"));
        Assert.NotNull(page.Find($"#rc-reason-{s_missingId}"));
        Assert.NotNull(page.Find("ul[aria-label='Why this event cannot close yet']"));
    }

    [Fact]
    public async Task Page_StaffMarkupWithEmphasis_NeverMentionsCostAsync()
    {
        _reconciliation.Current = Response(MixedLines());
        IRenderedComponent<EventReconciliation> page = RenderPage("Staff");
        await WaitForTextAsync(page, "Missing item");

        Assert.DoesNotContain("cost", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertBadge(IElement badge, string text, string toneClass)
    {
        Assert.Equal(text, badge.TextContent.Trim());
        Assert.True(badge.ClassList.Contains("badge"), badge.ClassName);
        Assert.True(badge.ClassList.Contains(toneClass), badge.ClassName);
    }

    private static IElement Card(IRenderedComponent<IComponent> page, string label) =>
        page.FindAll("article.reconciliation-card").FirstOrDefault(card => card.QuerySelector("h3")?.TextContent.Trim() == label)
            ?? throw new ElementNotFoundException($"card '{label}'");

    private static async Task WaitForTextAsync(IRenderedComponent<IComponent> page, string text) =>
        await page.WaitForAssertionAsync(
            () => Assert.Contains(text, page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

    private static List<EventReconciliationLineResponse> MixedLines() =>
    [
        Line(s_notCountedId, "Uncounted item", expected: 3, counted: null),
        Line(s_missingId, "Missing item", expected: 5, counted: 3),
        Line(s_surplusId, "Surplus item", expected: 2, counted: 5),
        Line(s_resolvedId, "Resolved item", expected: 4, counted: 3, isResolved: true),
        Line(s_matchesId, "Matching item", expected: 4, counted: 4),
        Line(s_secondNotCountedId, "Second uncounted item", expected: 1, counted: null),
    ];

    private static EventReconciliationLineResponse Line(Guid variantId, string label, int expected, int? counted, bool isResolved = false) =>
        new()
        {
            VariantId = variantId,
            Label = label,
            OpeningQuantity = expected + 1,
            Receipts = 0,
            TransfersIn = 0,
            RestockedReturns = 0,
            Sales = -1,
            TransfersOut = 0,
            Donations = 0,
            Damage = 0,
            Corrections = 0,
            ExpectedEndingQuantity = expected,
            CountedQuantity = counted,
            Variance = counted - expected,
            IsResolved = isResolved,
            RequiresCount = counted is null,
            ResolutionReason = isResolved ? "Sold off-register" : null,
        };

    private static EventReconciliationResponse Response(List<EventReconciliationLineResponse> lines) =>
        new()
        {
            EventId = s_eventId,
            Status = "InProgress",
            CanClose = false,
            Lines = lines,
            RemainingStock = [],
        };

    private IRenderedComponent<EventReconciliation> RenderPage(string role)
    {
        var auth = new FakeAuthApi(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "a@example.com", Role = role }));
        _context.Services.AddSingleton<IAuthApiClient>(auth);
        return _context.Render<EventReconciliation>(p => p.Add(x => x.EventId, s_eventId));
    }

    private sealed class FixedKeys : IIdempotencyKeyGenerator
    {
        public string NewKey() => "key-1";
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
        public EventReconciliationResponse Current { get; set; } = Response([]);

        public Task<ApiResult<EventReconciliationResponse>> GetReconciliationAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(Current));

        public Task<ApiResult<EventReconciliationResponse>> RecordCountAsync(Guid eventId, EventCountContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<EventReconciliationResponse>> ResolveVarianceAsync(Guid eventId, ResolveVarianceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<EventReconciliationResponse>> CloseEventAsync(Guid eventId, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeMarketsApi : IMarketsApiClient
    {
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

        public Task<ApiResult<StockTransferResponse>> ReturnEventStockAsync(Guid eventId, ReturnStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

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
