using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Markets;
using PenguinPlank.Web.Pages.Markets;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for the phone packing view and the printable Packing_List (requirements 14.2 to 14.6).
/// </summary>
public sealed class EventPackingComponentTests : IDisposable
{
    private static readonly Guid s_eventId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid s_variantId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid s_productItemId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid s_consumableItemId = Guid.Parse("cccccccc-0000-0000-0000-000000000002");
    private static readonly Guid s_equipmentItemId = Guid.Parse("cccccccc-0000-0000-0000-000000000003");

    private readonly BunitContext _context = new();
    private readonly FakeMarketsApi _markets = new();

    public EventPackingComponentTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddSingleton<IMarketsApiClient>(_markets);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
        var auth = new FakeAuthApi(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "a@example.com", Role = "Staff" }));
        _context.Services.AddSingleton<IAuthApiClient>(auth);
        _context.Services.AddSingleton<AuthSession>();
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task PackingView_GroupsLinesAndFlagsShortagesMissingEquipmentAndUnfinishedProductsAsync()
    {
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Shortage: short by 4");

        Assert.Equal(["Products", "Consumables", "Equipment"], page.FindAll(".packing-screen section h2").Select(h => h.TextContent));
        IElement product = page.Find("ul[aria-label='Products'] article");
        Assert.Equal(["Planned", "Allocated", "Packed"], product.QuerySelectorAll("dt").Select(dt => dt.TextContent));
        Assert.Equal(["10", "6", "2"], product.QuerySelectorAll("dd").Select(dd => dd.TextContent.Trim()));
        Assert.Equal("Not checked off", product.QuerySelector(".packing-badges span.text-body-secondary.small")!.TextContent);
        Assert.Contains("Unfinished: packed 2 of 10", product.TextContent, StringComparison.Ordinal);
        Assert.Contains("Missing equipment: not checked off", page.Find("ul[aria-label='Equipment'] article").TextContent, StringComparison.Ordinal);
        Assert.Contains("1 shortages, 1 missing equipment, 1 unfinished products.", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll(".packing-screen table"));
        Assert.DoesNotContain("fee", page.Find(".packing-screen").TextContent, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PackingView_Owner_OffersNoNewEventButtonAsync()
    {
        var owner = new FakeAuthApi(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "o@example.com", Role = "Owner" }));
        _context.Services.AddSingleton<IAuthApiClient>(owner);

        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Shortage: short by 4");

        Assert.Empty(page.FindAll("#new-event"));
    }

    [Fact]
    public async Task PackingView_SectionProgress_ShowsCheckedCountWithAccessibleBarAsync()
    {
        _markets.List = List(equipmentChecked: false) with
        {
            Products =
            [
                Line(s_productItemId, "Product", "Plank", 10, 2, isChecked: true),
                Line(Guid.NewGuid(), "Product", "Shelf", 4, 0),
            ],
        };
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Tent");

        IElement products = page.Find("#packing-list-progress-products");
        IElement progress = products.QuerySelector(".progress")!;
        Assert.Equal("progressbar", progress.GetAttribute("role"));
        Assert.Equal("1", progress.GetAttribute("aria-valuenow"));
        Assert.Equal("0", progress.GetAttribute("aria-valuemin"));
        Assert.Equal("2", progress.GetAttribute("aria-valuemax"));
        Assert.Equal("1 of 2 checked off", progress.GetAttribute("aria-label"));
        Assert.Equal("progress-bar bg-info", products.QuerySelector(".progress-bar")!.GetAttribute("class"));
        Assert.Equal("width: 50%", products.QuerySelector(".progress-bar")!.GetAttribute("style"));
        Assert.Contains("1 of 2 checked off", products.TextContent, StringComparison.Ordinal);

        IElement consumables = page.Find("#packing-list-progress-consumables");
        Assert.Equal("1 of 1 checked off", consumables.QuerySelector(".progress")!.GetAttribute("aria-label"));
        Assert.Equal("progress-bar bg-success", consumables.QuerySelector(".progress-bar")!.GetAttribute("class"));
        Assert.Equal("0 of 1 checked off", page.Find("#packing-list-progress-equipment .progress").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task PackingView_EmptySection_ShowsNoneWithoutProgressBarAsync()
    {
        _markets.List = List(equipmentChecked: true) with { Equipment = [] };
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Bags");

        Assert.Empty(page.FindAll("#packing-list-progress-equipment"));
        IElement equipmentSection = page.Find("section[aria-labelledby='packing-equipment-heading']");
        Assert.Contains("None.", equipmentSection.TextContent, StringComparison.Ordinal);
        Assert.Empty(equipmentSection.QuerySelectorAll(".progress"));
    }

    [Fact]
    public async Task PackingView_Cards_ShowQuantityBadgeForProductsAndConsumablesOnlyAsync()
    {
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Tent");

        IElement productBadge = page.Find("ul[aria-label='Products'] article .packing-badges span.badge");
        Assert.Equal("8 left to pack", productBadge.TextContent);
        Assert.Equal("badge text-bg-warning", productBadge.GetAttribute("class"));
        Assert.Contains(
            page.FindAll("ul[aria-label='Consumables'] article .packing-badges span.badge"),
            badge => badge.TextContent == "Fully packed" && badge.GetAttribute("class") == "badge text-bg-success");
        Assert.DoesNotContain(
            page.FindAll("ul[aria-label='Equipment'] article .packing-badges span.badge"),
            badge => badge.TextContent.Contains("pack", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task PackingView_Cards_ShowProblemBadgesAndKeepProblemTextAndBorderAsync()
    {
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Tent");

        IElement product = page.Find("ul[aria-label='Products'] article");
        Assert.Equal(
            ["8 left to pack | badge text-bg-warning", "Short 4 | badge text-bg-danger", "Unfinished | badge text-bg-warning"],
            product.QuerySelectorAll(".packing-badges span.badge").Select(b => b.TextContent + " | " + b.GetAttribute("class")));
        Assert.Equal(
            ["Shortage: short by 4", "Unfinished: packed 2 of 10"],
            product.QuerySelectorAll("p.packing-problem").Select(p => p.TextContent));
        Assert.Contains("border-danger", product.GetAttribute("class"), StringComparison.Ordinal);

        IElement equipment = page.Find("ul[aria-label='Equipment'] article");
        IElement missing = Assert.Single(equipment.QuerySelectorAll(".packing-badges span.badge"));
        Assert.Equal("Missing equipment", missing.TextContent);
        Assert.Equal("badge text-bg-danger", missing.GetAttribute("class"));
        Assert.Contains("Missing equipment: not checked off", equipment.TextContent, StringComparison.Ordinal);

        IElement consumable = page.Find("ul[aria-label='Consumables'] article");
        Assert.Empty(consumable.QuerySelectorAll("p.packing-problem"));
        Assert.DoesNotContain("border-danger", consumable.GetAttribute("class"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PackingView_Cards_ShowChecklistIndicatorWithoutChecklistRowAsync()
    {
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Tent");

        IElement consumable = page.Find("ul[aria-label='Consumables'] article");
        Assert.Contains(
            consumable.QuerySelectorAll(".packing-badges span.badge"),
            badge => badge.TextContent == "Checked off" && badge.GetAttribute("class") == "badge text-bg-success");
        Assert.Empty(consumable.QuerySelectorAll(".packing-badges span.text-body-secondary"));

        IElement product = page.Find("ul[aria-label='Products'] article");
        IElement muted = Assert.Single(product.QuerySelectorAll(".packing-badges span.text-body-secondary.small"));
        Assert.Equal("Not checked off", muted.TextContent);
        Assert.DoesNotContain(product.QuerySelectorAll(".packing-badges span.badge"), badge => badge.TextContent == "Checked off");

        Assert.DoesNotContain(page.FindAll(".packing-screen dt"), dt => dt.TextContent == "Checklist");
        Assert.NotNull(page.Find($"#pl-check-{s_productItemId}"));
        Assert.NotNull(page.Find($"label[for='pl-check-{s_productItemId}']"));
    }

    [Fact]
    public async Task PackingView_StaffMarkup_NeverMentionsCostAsync()
    {
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Tent");

        Assert.DoesNotContain("cost", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PackingView_Cards_HaveAccessibleNamesAndLabelledCheckboxesAsync()
    {
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Plank");

        foreach (IElement card in page.FindAll(".packing-screen article"))
        {
            string headingId = card.GetAttribute("aria-labelledby")!;
            Assert.False(string.IsNullOrWhiteSpace(page.Find("#" + headingId).TextContent));
        }

        Assert.Equal(3, page.FindAll(".packing-screen input[type='checkbox']").Count);
        foreach (IElement box in page.FindAll(".packing-screen input[type='checkbox']"))
        {
            Assert.NotEmpty(page.FindAll($"label[for='{box.Id}']"));
        }

        Assert.Contains(
            page.FindAll("button"),
            b => b.GetAttribute("aria-label") == "Pack and transfer 8 of Plank to the event");
    }

    [Fact]
    public async Task PackingView_CheckWithConnectivityLoss_ShowsUnsavedKeepsBoxUncheckedAndRetryReusesKeyAsync()
    {
        _markets.CheckResult = ApiResult.Failure(Error(ApiErrorKind.Connectivity));
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Tent");

        page.Find($"#pl-check-{s_equipmentItemId}").Click();
        await WaitForTextAsync(page, "nothing is queued");

        Assert.False(page.Find($"#pl-check-{s_equipmentItemId}").HasAttribute("checked"));
        Assert.Single(_markets.CheckCalls);

        _markets.CheckResult = ApiResult.Success();
        _markets.List = List(equipmentChecked: true);
        Button(page, "Try again").Click();
        await WaitForTextAsync(page, "Checklist updated. No stock was moved.");

        await page.WaitForAssertionAsync(
            () => Assert.True(page.Find($"#pl-check-{s_equipmentItemId}").HasAttribute("checked")),
            TimeSpan.FromSeconds(5));
        Assert.Equal(["key-1", "key-1"], _markets.CheckCalls.Select(c => c.Key));
        Assert.Equal(["equip-v1", "equip-v1"], _markets.CheckCalls.Select(c => c.ETag));
        Assert.Empty(_markets.PackCalls);
    }

    [Fact]
    public async Task PackingView_CheckConfirmedByApi_ShowsBoxCheckedFromReloadedListAsync()
    {
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Tent");
        _markets.List = List(equipmentChecked: true);

        page.Find($"#pl-check-{s_equipmentItemId}").Click();

        await page.WaitForAssertionAsync(
            () => Assert.True(page.Find($"#pl-check-{s_equipmentItemId}").HasAttribute("checked")),
            TimeSpan.FromSeconds(5));
        CheckCall call = Assert.Single(_markets.CheckCalls);
        Assert.True(call.Request.IsChecked);
    }

    [Fact]
    public async Task PackingView_PackProduct_SendsRemainingQuantityWithKeyAndStatesTransferAsync()
    {
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Pack and transfer 8 to event");

        Button(page, "Pack and transfer 8 to event").Click();
        await WaitForTextAsync(page, "Packed 8 for the event.");

        PackCall call = Assert.Single(_markets.PackCalls);
        Assert.Equal(s_productItemId, call.ItemId);
        Assert.Equal(8, call.Request.Quantity);
        Assert.Equal("key-1", call.Key);
        Assert.Empty(_markets.CheckCalls);
    }

    [Fact]
    public async Task PackingView_CanceledEvent_OffersNoActionsAsync()
    {
        _markets.Event = Event("Canceled");
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Tent");

        Assert.Empty(page.FindAll(".packing-screen input[type='checkbox']"));
        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Contains("Pack and transfer", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PackingView_PrintButton_OpensBrowserPrintDialogAsync()
    {
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Tent");

        Button(page, "Print packing list").Click();

        await page.WaitForAssertionAsync(
            () => Assert.Single(_context.JSInterop.Invocations, i => i.Identifier == "print"),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task PackingView_PrintLayout_ListsEveryGroupWithQuantitiesAndFlagsInTablesAsync()
    {
        IRenderedComponent<EventPacking> page = RenderPage();
        await WaitForTextAsync(page, "Tent");

        IElement print = page.Find("section.packing-print");
        Assert.Equal(["Products", "Consumables", "Equipment"], print.QuerySelectorAll("h3").Select(h => h.TextContent));
        Assert.Equal(3, print.QuerySelectorAll("table").Length);
        Assert.Empty(print.QuerySelectorAll("button, a, input"));
        IElement productRow = print.QuerySelector("table[aria-label='Products to pack'] tbody tr")!;
        Assert.Equal(["10", "6", "2"], productRow.QuerySelectorAll("td").Take(3).Select(td => td.TextContent));
        Assert.Contains("Shortage: short by 4", productRow.TextContent, StringComparison.Ordinal);
        Assert.Contains("Not checked", productRow.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PackingView_LoadFailure_ShowsErrorAndRetriesAsync()
    {
        _markets.ListResult = ApiResult.Failure<PackingListResponse>(Error(ApiErrorKind.Connectivity));
        IRenderedComponent<EventPacking> page = RenderPage();
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("button")), TimeSpan.FromSeconds(5));

        _markets.ListResult = null;
        Button(page, "Try again").Click();

        await WaitForTextAsync(page, "Tent");
    }

    [Fact]
    public void DescribeProblems_LineWithoutProblems_ReturnsEmpty()
    {
        PackingListLineResponse line = Line(s_productItemId, "Product", "Plank", planned: 4, packed: 4);

        Assert.Empty(PackingListView.DescribeProblems(line));
    }

    [Fact]
    public void DescribeSummary_NothingOutstanding_StatesSo()
    {
        PackingListResponse list = List(false) with { ShortageCount = 0, MissingEquipmentCount = 0, UnfinishedProductCount = 0 };

        Assert.Equal("No shortages, missing equipment or unfinished products.", PackingListView.DescribeSummary(list));
    }

    private static IElement Button(IRenderedComponent<IComponent> page, string label) =>
        page.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == label)
            ?? throw new ElementNotFoundException($"button '{label}'");

    private static async Task WaitForTextAsync(IRenderedComponent<IComponent> page, string text) =>
        await page.WaitForAssertionAsync(
            () => Assert.Contains(text, page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

    private static ApiError Error(ApiErrorKind kind) => new(kind, null, null, "title", null, null);

    private static EventResponse Event(string status = "Planned") =>
        new()
        {
            EventId = s_eventId,
            Name = "Spring Market",
            Timezone = "America/Chicago",
            Start = new DateTime(2026, 5, 2, 9, 0, 0, DateTimeKind.Unspecified),
            End = new DateTime(2026, 5, 2, 17, 0, 0, DateTimeKind.Unspecified),
            Status = status,
            PublicationState = "Draft",
            LocationId = Guid.NewGuid(),
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
            ETag = "v1",
        };

    private static PackingListLineResponse Line(
        Guid itemId,
        string kind,
        string label,
        int planned,
        int packed,
        int allocated = 0,
        bool isChecked = false,
        int shortage = 0,
        bool missing = false,
        bool unfinished = false) =>
        new()
        {
            ItemId = itemId,
            Kind = kind,
            ReferenceId = kind == "Product" ? s_variantId : null,
            Label = label,
            PlannedQuantity = planned,
            AllocatedQuantity = allocated,
            PackedQuantity = packed,
            IsChecked = isChecked,
            ShortageQuantity = shortage,
            IsMissingEquipment = missing,
            IsUnfinishedProduct = unfinished,
        };

    private static PackingListResponse List(bool equipmentChecked) =>
        new()
        {
            EventId = s_eventId,
            EventName = "Spring Market",
            Products = [Line(s_productItemId, "Product", "Plank", 10, 2, allocated: 6, shortage: 4, unfinished: true)],
            Consumables = [Line(s_consumableItemId, "Consumable", "Bags", 50, 50, isChecked: true)],
            Equipment = [Line(s_equipmentItemId, "Equipment", "Tent", 1, 0, isChecked: equipmentChecked, missing: !equipmentChecked)],
            ShortageCount = 1,
            MissingEquipmentCount = equipmentChecked ? 0 : 1,
            UnfinishedProductCount = 1,
        };

    private static EventPackingItemsResponse Items() =>
        new()
        {
            EventId = s_eventId,
            Products = [Item(s_productItemId, "Product", "Plank", 10, "item-v1")],
            Consumables = [Item(s_consumableItemId, "Consumable", "Bags", 50, "cons-v1")],
            Equipment = [Item(s_equipmentItemId, "Equipment", "Tent", 1, "equip-v1")],
        };

    private static EventPackingItemResponse Item(Guid itemId, string kind, string label, int planned, string eTag) =>
        new()
        {
            ItemId = itemId,
            Kind = kind,
            ReferenceId = kind == "Product" ? s_variantId : null,
            Label = label,
            PlannedQuantity = planned,
            ActualQuantity = 0,
            IsChecked = false,
            ETag = eTag,
        };

    private IRenderedComponent<EventPacking> RenderPage() =>
        _context.Render<EventPacking>(p => p.Add(x => x.EventId, s_eventId));

    private sealed record PackCall(Guid ItemId, PackItemContract Request, string? Key);

    private sealed record CheckCall(Guid ItemId, CheckPackingItemContract Request, string ETag, string? Key);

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

    private sealed class FakeMarketsApi : IMarketsApiClient
    {
        public EventResponse Event { get; set; } = EventPackingComponentTests.Event();

        public PackingListResponse List { get; set; } = EventPackingComponentTests.List(equipmentChecked: false);

        public ApiResult<PackingListResponse>? ListResult { get; set; }

        public ApiResult CheckResult { get; set; } = ApiResult.Success();

        public List<PackCall> PackCalls { get; } = [];

        public List<CheckCall> CheckCalls { get; } = [];

        public Task<ApiResult<PackingListResponse>> GetPackingListAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ListResult ?? ApiResult.Success(List));

        public Task<ApiResult<EventResponse>> GetEventAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(Event));

        public Task<ApiResult<EventPackingItemsResponse>> GetPackingItemsAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(Items()));

        public Task<ApiResult<EventAllocationsResponse>> GetAllocationsAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new EventAllocationsResponse { EventId = eventId, Variants = [], Allocations = [] }));

        public Task<ApiResult<StockTransferResponse>> PackItemAsync(Guid packingItemId, PackItemContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            PackCalls.Add(new PackCall(packingItemId, request, idempotencyKey));
            return Task.FromResult(ApiResult.Success(new StockTransferResponse { MovementId = Guid.NewGuid() }));
        }

        public Task<ApiResult> CheckPackingItemAsync(Guid packingItemId, CheckPackingItemContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            CheckCalls.Add(new CheckCall(packingItemId, request, eTag, idempotencyKey));
            return Task.FromResult(CheckResult);
        }

        public Task<ApiResult<PagedResponse<EventResponse>>> ListEventsAsync(EventListQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreateEventAsync(EventContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> UpdateEventAsync(Guid eventId, EventContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> ChangeEventStatusAsync(Guid eventId, ChangeEventStatusContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CancelEventResponse>> CancelEventAsync(Guid eventId, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<PagedResponse<PackingTemplateResponse>>> ListPackingTemplatesAsync(PagingOptions? paging = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<PackingTemplateResponse>> GetPackingTemplateAsync(Guid templateId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreatePackingTemplateAsync(PackingTemplateContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<PackingPlanCreatedResponse>> CreatePackingPlanAsync(Guid eventId, CreatePackingPlanContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<AllocationCreatedResponse>> CreateAllocationAsync(Guid eventId, CreateAllocationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> ReleaseAllocationAsync(Guid allocationId, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockTransferResponse>> ReturnEventStockAsync(Guid eventId, ReturnStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
