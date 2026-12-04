using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Markets;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for the Event list, form, and details views: allocation shortages, explicit transfer
/// semantics for packing and returns, stale-edit and connectivity handling, and Owner-only controls.
/// </summary>
public sealed class EventViewsComponentTests : IDisposable
{
    private static readonly Guid s_eventId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid s_variantId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid s_itemId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid s_equipmentId = Guid.Parse("cccccccc-0000-0000-0000-000000000002");
    private static readonly Guid s_locationId = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid s_allocationId = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");

    private readonly BunitContext _context = new();
    private readonly FakeMarketsApi _markets = new();
    private readonly FakeInventoryApi _inventory = new();

    public EventViewsComponentTests()
    {
        _context.Services.AddSingleton<IMarketsApiClient>(_markets);
        _context.Services.AddSingleton<IInventoryApiClient>(_inventory);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task EventList_Owner_ShowsFeesAndNewEventLinkAsync()
    {
        SignIn("Owner");
        _markets.Events = [Event(applicationFee: 25m, boothFee: 100m)];

        IRenderedComponent<EventList> page = _context.Render<EventList>();
        await WaitForTextAsync(page, "Spring Market");

        Assert.Contains("Application fee", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Booth fee", page.Markup, StringComparison.Ordinal);
        Assert.Contains(page.FindAll("nav a"), link => link.TextContent == "New event");
        Assert.NotEmpty(page.FindAll("table[aria-label='Events']"));
    }

    [Fact]
    public async Task EventList_Staff_ShowsNoFeesAndNoNewEventLinkAsync()
    {
        SignIn("Staff");
        _markets.Events = [Event()];

        IRenderedComponent<EventList> page = _context.Render<EventList>();
        await WaitForTextAsync(page, "Spring Market");

        Assert.DoesNotContain("fee", page.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(page.FindAll("nav a"), link => link.TextContent == "New event");
    }

    [Fact]
    public async Task EventList_FilterByStatus_SendsStatusInQueryAsync()
    {
        SignIn("Staff");
        _markets.Events = [Event()];
        IRenderedComponent<EventList> page = _context.Render<EventList>();
        await WaitForTextAsync(page, "Spring Market");

        page.Find("#event-status-filter").Change("Accepted");
        page.Find("form[role='search']").Submit();
        await page.WaitForAssertionAsync(() => Assert.Equal("Accepted", _markets.ListQueries.Last().Status), TimeSpan.FromSeconds(5));

        Assert.Equal(1, _markets.ListQueries.Last().Paging.Page);
    }

    [Fact]
    public async Task EventDetails_Allocations_ShowPlannedAllocatedPackedAndShortageAsync()
    {
        SignIn("Staff");
        _markets.Allocations = Allocations(planned: 10, allocated: 6, packed: 2, shortage: 4);

        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Short by 4");

        IElement table = page.Find("table[aria-label='Variant allocation summary']");
        string[] terms = [.. table.QuerySelectorAll("thead th").Select(th => th.TextContent)];
        string[] values = [.. table.QuerySelectorAll("tbody tr td").Select(td => td.TextContent.Trim())];
        Assert.Equal(["Variant", "Planned", "Allocated", "Packed", "Shortage"], terms);
        Assert.Equal(["10", "6", "2", "Short by 4"], values);
    }

    [Fact]
    public async Task EventDetails_Staff_HasNoAllocateFormReleaseButtonOrFeesAsync()
    {
        SignIn("Staff");
        _markets.Allocations = Allocations(10, 6, 2, 4);

        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Short by 4");

        Assert.Empty(page.FindAll("#allocation-variant"));
        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Contains("Release allocation", StringComparison.Ordinal));
        Assert.DoesNotContain("fee", page.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(page.FindAll("a[href$='/edit']"));
    }

    [Fact]
    public async Task EventDetails_Owner_AllocatesStockWithIdempotencyKeyAndReloadsAsync()
    {
        SignIn("Owner");
        _markets.Allocations = Allocations(10, 6, 2, 4);
        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Short by 4");

        page.Find("#allocation-variant").Change(s_variantId.ToString());
        page.Find("#allocation-quantity").Change("4");
        page.Find("form[aria-label='Allocate stock']").Submit();
        await WaitForTextAsync(page, "Stock allocated. Nothing was moved yet.");

        (Guid eventId, CreateAllocationContract request, string? key) = Assert.Single(_markets.AllocateCalls);
        Assert.Equal(s_eventId, eventId);
        Assert.Equal(s_variantId, request.VariantId);
        Assert.Equal(4, request.Quantity);
        Assert.Equal("key-1", key);
        Assert.True(_markets.AllocationReads >= 2);
    }

    [Fact]
    public async Task EventDetails_Owner_ReleasesReservedAllocationWithItsETagAsync()
    {
        SignIn("Owner");
        _markets.Allocations = Allocations(10, 6, 2, 4);
        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Short by 4");

        Button(page, "Release allocation").Click();
        await WaitForTextAsync(page, "Allocation released.");

        Assert.Equal((s_allocationId, "alloc-v1"), _markets.ReleaseCalls.Single());
    }

    [Fact]
    public async Task EventDetails_PackQuantity_TransfersStockAndStatesTheTransferAsync()
    {
        SignIn("Staff");
        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Pack and transfer to event");

        page.Find($"#pack-qty-{s_itemId}").Change("3");
        Button(page, "Pack and transfer to event").Click();
        await WaitForTextAsync(page, "Packed 3 and transferred to the event location.");

        PackCall call = Assert.Single(_markets.PackCalls);
        Assert.Equal(s_itemId, call.ItemId);
        Assert.Equal(3, call.Request.Quantity);
        Assert.Null(call.Request.PieceIds);
        Assert.Empty(_markets.CheckCalls);
    }

    [Fact]
    public async Task EventDetails_ChecklistCheckbox_RecordsCheckOnlyAndShowsCheckedOnlyAfterApiConfirmsAsync()
    {
        SignIn("Staff");
        _markets.CheckResult = ApiResult.Failure(Error(ApiErrorKind.Connectivity));
        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Checked off the list");

        page.Find($"#check-{s_itemId}").Click();
        await WaitForTextAsync(page, "nothing is queued");

        Assert.False(page.Find($"#check-{s_itemId}").HasAttribute("checked"));
        Assert.Empty(_markets.PackCalls);

        _markets.CheckResult = ApiResult.Success();
        _markets.PackingItems = Packing(isChecked: true);
        Button(page, "Try again").Click();
        await WaitForTextAsync(page, "Checklist updated. No stock was moved.");

        await page.WaitForAssertionAsync(
            () => Assert.True(page.Find($"#check-{s_itemId}").HasAttribute("checked")),
            TimeSpan.FromSeconds(5));
        Assert.Empty(_markets.PackCalls);
        Assert.Equal(["item-v1", "item-v1"], _markets.CheckCalls.Select(c => c.ETag));
        Assert.Equal(["key-1", "key-1"], _markets.CheckCalls.Select(c => c.Key));
    }

    [Fact]
    public async Task EventDetails_PackWithConnectivityLoss_ShowsUnsavedAndRetryReusesKeyAsync()
    {
        SignIn("Staff");
        _markets.PackResults.Enqueue(ApiResult.Failure<StockTransferResponse>(Error(ApiErrorKind.Connectivity)));
        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Pack and transfer to event");

        Button(page, "Pack and transfer to event").Click();
        await WaitForTextAsync(page, "Could not reach the server");

        Assert.Equal("alert", page.Find("div[aria-live]").GetAttribute("role"));
        Button(page, "Try again").Click();
        await WaitForTextAsync(page, "transferred to the event location");

        Assert.Equal(["key-1", "key-1"], _markets.PackCalls.Select(c => c.Key));
    }

    [Fact]
    public async Task EventDetails_StatusChangeStaleVersion_ShowsRefreshPromptAndReloadsOnRequestAsync()
    {
        SignIn("Staff");
        _markets.StatusResult = ApiResult.Failure(Error(ApiErrorKind.StaleVersion));
        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Mark as accepted");

        Button(page, "Mark as accepted").Click();
        await WaitForTextAsync(page, "changed by someone else");

        Assert.Equal(1, _markets.EventReads);
        Assert.Equal("v1", _markets.StatusCalls.Single().ETag);

        _markets.Event = Event(eTag: "v2", status: "Accepted");
        Button(page, "Reload latest version").Click();
        await page.WaitForAssertionAsync(() => Assert.Equal(2, _markets.EventReads), TimeSpan.FromSeconds(5));

        Assert.DoesNotContain("changed by someone else", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EventDetails_Cancel_RequiresConfirmationThenListsQuantitiesStillToReturnAsync()
    {
        SignIn("Staff");
        _markets.CancelResult = ApiResult.Success(new CancelEventResponse
        {
            EventId = s_eventId,
            IsCanceled = true,
            StockToReturn = [new StockToReturnResponse { VariantId = s_variantId, Label = "Plank", Quantity = 7, PieceIds = [] }],
        });
        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Cancel event");

        Button(page, "Cancel event").Click();
        Assert.Empty(_markets.CancelCalls);
        Button(page, "Yes, cancel this event").Click();
        await WaitForTextAsync(page, "Stock was not moved");

        Assert.Single(_markets.CancelCalls);
        Assert.Equal("Plank: 7", page.Find("ul[aria-label='Stock still to return'] li").TextContent);
    }

    [Fact]
    public async Task EventDetails_ReturnStock_SendsEnteredQuantityAndLabelsTheMovementAsync()
    {
        SignIn("Staff");
        _inventory.Balances = [new InventoryBalanceResponse { BalanceId = Guid.NewGuid(), VariantId = s_variantId, LocationId = s_locationId, Quantity = 5, ETag = "b1" }];
        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Return to workshop (moves stock)");

        page.Find($"#return-qty-{s_variantId}").Change("2");
        page.Find("form[aria-label='Return stock to the workshop']").Submit();
        await WaitForTextAsync(page, "Stock returned to the workshop.");

        ReturnStockLineContract line = Assert.Single(_markets.ReturnCalls.Single().Lines!);
        Assert.Equal(s_variantId, line.VariantId);
        Assert.Equal(2, line.Quantity);
        Assert.Null(line.PieceId);
    }

    [Fact]
    public async Task EventDetails_NoPlan_OffersTemplatesAndCreatesPlanAsync()
    {
        SignIn("Staff");
        _markets.PackingItems = new EventPackingItemsResponse { EventId = s_eventId, Products = [], Consumables = [], Equipment = [] };
        _markets.Templates =
        [
            new PackingTemplateResponse
            {
                TemplateId = Guid.Parse("ffffffff-0000-0000-0000-000000000001"),
                Name = "Weekend booth",
                IsActive = true,
                ItemCount = 1,
                Items = [new PackingTemplateItemResponse { ItemId = Guid.NewGuid(), Kind = "Consumable", Label = "Bags", PlannedQuantity = 50 }],
                CreatedAtUtc = DateTimeOffset.UnixEpoch,
                ETag = "t1",
            },
        ];
        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Weekend booth");

        Button(page, "Create packing plan").Click();
        await WaitForTextAsync(page, "Packing plan created with 1 items.");

        Assert.Equal(Guid.Parse("ffffffff-0000-0000-0000-000000000001"), _markets.PlanCalls.Single().TemplateId);
    }

    [Fact]
    public async Task EventDetails_CanceledEvent_OffersNoPackOrCancelActionsAsync()
    {
        SignIn("Owner");
        _markets.Event = Event(status: "Canceled");
        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "no longer accepts packing");

        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Contains("Pack and transfer", StringComparison.Ordinal));
        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Trim() == "Cancel event");
        Assert.Empty(page.FindAll("#allocation-variant"));
    }

    [Fact]
    public async Task EventForm_Staff_ShowsOwnerOnlyMessageAndNoFormAsync()
    {
        SignIn("Staff");

        IRenderedComponent<EventForm> page = _context.Render<EventForm>();
        await WaitForTextAsync(page, "Only the owner can create or edit events.");

        Assert.Empty(page.FindAll("form"));
    }

    [Fact]
    public async Task EventForm_OwnerCreate_PostsTrimmedContractWithKeyAsync()
    {
        SignIn("Owner");
        IRenderedComponent<EventForm> page = _context.Render<EventForm>();
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("#event-name")), TimeSpan.FromSeconds(5));

        page.Find("#event-name").Input("  Fall Fair ");
        page.Find("#event-venue").Input("Hall");
        page.Find("#event-timezone").Change("America/Chicago");
        page.Find("#event-start").Change("2026-10-01T09:00");
        page.Find("#event-end").Change("2026-10-01T17:00");
        page.Find("#event-booth-fee").Change("75.50");
        page.Find("form").Submit();
        await page.WaitForAssertionAsync(() => Assert.Single(_markets.CreateCalls), TimeSpan.FromSeconds(5));

        (EventContract request, string? key) = _markets.CreateCalls.Single();
        Assert.Equal("Fall Fair", request.Name);
        Assert.Equal("America/Chicago", request.Timezone);
        Assert.Equal(75.50m, request.BoothFee);
        Assert.Equal("key-1", key);
    }

    [Fact]
    public async Task EventForm_MissingRequiredFields_ShowsProblemsAndDoesNotPostAsync()
    {
        SignIn("Owner");
        IRenderedComponent<EventForm> page = _context.Render<EventForm>();
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("#event-name")), TimeSpan.FromSeconds(5));

        page.Find("form").Submit();
        await WaitForTextAsync(page, "Name is required.");

        Assert.Empty(_markets.CreateCalls);
    }

    [Fact]
    public async Task EventForm_EditStaleVersion_ShowsRefreshPromptKeepsEditAndDoesNotOverwriteAsync()
    {
        SignIn("Owner");
        _markets.UpdateResult = ApiResult.Failure(Error(ApiErrorKind.StaleVersion));
        IRenderedComponent<EventForm> page = _context.Render<EventForm>(p => p.Add(x => x.EventId, s_eventId));
        await page.WaitForAssertionAsync(() => Assert.Equal("Spring Market", page.Find("#event-name").GetAttribute("value")), TimeSpan.FromSeconds(5));

        page.Find("#event-name").Input("My edit");
        page.Find("form").Submit();
        await WaitForTextAsync(page, "changed by someone else");

        Assert.Equal("v1", _markets.UpdateCalls.Single().ETag);
        Assert.Equal("My edit", page.Find("#event-name").GetAttribute("value"));
        Assert.True(Button(page, "Save changes").HasAttribute("disabled"));

        _markets.Event = Event(name: "Server name", eTag: "v2");
        Button(page, "Reload latest version").Click();
        await page.WaitForAssertionAsync(() => Assert.Equal("Server name", page.Find("#event-name").GetAttribute("value")), TimeSpan.FromSeconds(5));
        Assert.Single(_markets.UpdateCalls);
    }

    private static IElement Button(IRenderedComponent<IComponent> page, string label) =>
        page.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == label)
            ?? throw new ElementNotFoundException($"button '{label}'");

    private static async Task WaitForTextAsync(IRenderedComponent<IComponent> page, string text) =>
        await page.WaitForAssertionAsync(
            () => Assert.Contains(text, page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

    private static ApiError Error(ApiErrorKind kind) => new(kind, null, null, "title", null, null);

    private static EventResponse Event(
        string name = "Spring Market",
        string status = "Planned",
        string eTag = "v1",
        decimal? applicationFee = null,
        decimal? boothFee = null) =>
        new()
        {
            EventId = s_eventId,
            Name = name,
            Venue = "Town Square",
            Timezone = "America/Chicago",
            Start = new DateTime(2026, 5, 2, 9, 0, 0, DateTimeKind.Unspecified),
            End = new DateTime(2026, 5, 2, 17, 0, 0, DateTimeKind.Unspecified),
            Status = status,
            PublicationState = "Draft",
            LocationId = s_locationId,
            LocationCode = "EVT-1",
            ApplicationFee = applicationFee,
            BoothFee = boothFee,
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
            ETag = eTag,
        };

    private static EventAllocationsResponse Allocations(int planned, int allocated, int packed, int shortage) =>
        new()
        {
            EventId = s_eventId,
            Variants =
            [
                new EventAllocationVariantResponse
                {
                    VariantId = s_variantId,
                    Label = "Plank",
                    PlannedQuantity = planned,
                    AllocatedQuantity = allocated,
                    PackedQuantity = packed,
                    ShortageQuantity = shortage,
                },
            ],
            Allocations =
            [
                new AllocationResponse
                {
                    AllocationId = s_allocationId,
                    VariantId = s_variantId,
                    AllocatedQuantity = allocated,
                    FulfilledQuantity = packed,
                    State = "Reserved",
                    ETag = "alloc-v1",
                },
            ],
        };

    private static EventPackingItemsResponse Packing(bool isChecked) =>
        new()
        {
            EventId = s_eventId,
            Products =
            [
                new EventPackingItemResponse
                {
                    ItemId = s_itemId,
                    Kind = "Product",
                    ReferenceId = s_variantId,
                    Label = "Plank",
                    PlannedQuantity = 10,
                    ActualQuantity = 2,
                    IsChecked = isChecked,
                    ETag = "item-v1",
                },
            ],
            Consumables = [],
            Equipment =
            [
                new EventPackingItemResponse
                {
                    ItemId = s_equipmentId,
                    Kind = "Equipment",
                    Label = "Tent",
                    PlannedQuantity = 1,
                    ActualQuantity = 0,
                    IsChecked = false,
                    ETag = "equip-v1",
                },
            ],
        };

    private void SignIn(string role)
    {
        var auth = new FakeAuthApi(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "a@example.com", Role = role }));
        _context.Services.AddSingleton<IAuthApiClient>(auth);
        _context.Services.AddSingleton<AuthSession>();
        _markets.Event = Event(applicationFee: role == "Owner" ? 25m : null, boothFee: role == "Owner" ? 100m : null);
        _markets.Allocations = Allocations(10, 6, 2, 4);
        _markets.PackingItems = Packing(isChecked: false);
    }

    private IRenderedComponent<EventDetails> RenderDetails() =>
        _context.Render<EventDetails>(p => p.Add(x => x.EventId, s_eventId));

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

    private sealed class FakeInventoryApi : IInventoryApiClient
    {
        public IReadOnlyList<InventoryBalanceResponse> Balances { get; set; } = [];

        public Task<ApiResult<PagedResponse<InventoryBalanceResponse>>> ListBalancesAsync(InventoryBalanceQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<InventoryBalanceResponse>
            {
                Items = Balances,
                TotalCount = Balances.Count,
                PageNumber = 1,
                PageSize = 100,
            }));

        public Task<ApiResult<AvailableStockResponse>> GetAvailableStockAsync(Guid variantId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<PagedResponse<InventoryMovementResponse>>> ListMovementsAsync(InventoryMovementQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<ItemLookupResponse>> LookupItemAsync(string code, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> ReceiveStockAsync(ReceiveStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> TransferStockAsync(TransferStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> AdjustStockAsync(AdjustStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> RecordDamageAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> RecordDonationAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeMarketsApi : IMarketsApiClient
    {
        public EventResponse Event { get; set; } = null!;

        public IReadOnlyList<EventResponse> Events { get; set; } = [];

        public EventAllocationsResponse Allocations { get; set; } = null!;

        public EventPackingItemsResponse PackingItems { get; set; } = null!;

        public IReadOnlyList<PackingTemplateResponse> Templates { get; set; } = [];

        public ApiResult CheckResult { get; set; } = ApiResult.Success();

        public ApiResult StatusResult { get; set; } = ApiResult.Success();

        public ApiResult UpdateResult { get; set; } = ApiResult.Success();

        public ApiResult<CancelEventResponse> CancelResult { get; set; } =
            ApiResult.Failure<CancelEventResponse>(new ApiError(ApiErrorKind.Unexpected, null, null, "unset", null, null));

        public Queue<ApiResult<StockTransferResponse>> PackResults { get; } = new();

        public List<EventListQuery> ListQueries { get; } = [];

        public List<(Guid EventId, CreateAllocationContract Request, string? Key)> AllocateCalls { get; } = [];

        public List<(Guid AllocationId, string ETag)> ReleaseCalls { get; } = [];

        public List<PackCall> PackCalls { get; } = [];

        public List<CheckCall> CheckCalls { get; } = [];

        public List<(ChangeEventStatusContract Request, string ETag)> StatusCalls { get; } = [];

        public List<string?> CancelCalls { get; } = [];

        public List<ReturnStockContract> ReturnCalls { get; } = [];

        public List<CreatePackingPlanContract> PlanCalls { get; } = [];

        public List<(EventContract Request, string? Key)> CreateCalls { get; } = [];

        public List<(EventContract Request, string ETag)> UpdateCalls { get; } = [];

        public int EventReads { get; private set; }

        public int AllocationReads { get; private set; }

        public Task<ApiResult<PagedResponse<EventResponse>>> ListEventsAsync(EventListQuery query, CancellationToken cancellationToken = default)
        {
            ListQueries.Add(query);
            return Task.FromResult(ApiResult.Success(new PagedResponse<EventResponse>
            {
                Items = Events,
                TotalCount = Events.Count,
                PageNumber = query.Paging.Page ?? 1,
                PageSize = 20,
            }));
        }

        public Task<ApiResult<EventResponse>> GetEventAsync(Guid eventId, CancellationToken cancellationToken = default)
        {
            EventReads++;
            return Task.FromResult(ApiResult.Success(Event));
        }

        public Task<ApiResult<CreatedResource>> CreateEventAsync(EventContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            CreateCalls.Add((request, idempotencyKey));
            return Task.FromResult(ApiResult.Success(new CreatedResource { Id = Guid.NewGuid() }));
        }

        public Task<ApiResult> UpdateEventAsync(Guid eventId, EventContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            UpdateCalls.Add((request, eTag));
            return Task.FromResult(UpdateResult);
        }

        public Task<ApiResult> ChangeEventStatusAsync(Guid eventId, ChangeEventStatusContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            StatusCalls.Add((request, eTag));
            return Task.FromResult(StatusResult);
        }

        public Task<ApiResult<CancelEventResponse>> CancelEventAsync(Guid eventId, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            CancelCalls.Add(idempotencyKey);
            return Task.FromResult(CancelResult);
        }

        public Task<ApiResult<PagedResponse<PackingTemplateResponse>>> ListPackingTemplatesAsync(PagingOptions? paging = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<PackingTemplateResponse>
            {
                Items = Templates,
                TotalCount = Templates.Count,
                PageNumber = 1,
                PageSize = 50,
            }));

        public Task<ApiResult<PackingTemplateResponse>> GetPackingTemplateAsync(Guid templateId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CreatedResource>> CreatePackingTemplateAsync(PackingTemplateContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<EventPackingItemsResponse>> GetPackingItemsAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(PackingItems));

        public Task<ApiResult<PackingPlanCreatedResponse>> CreatePackingPlanAsync(Guid eventId, CreatePackingPlanContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            PlanCalls.Add(request);
            return Task.FromResult(ApiResult.Success(new PackingPlanCreatedResponse { EventId = eventId, ItemCount = 1 }));
        }

        public Task<ApiResult<EventAllocationsResponse>> GetAllocationsAsync(Guid eventId, CancellationToken cancellationToken = default)
        {
            AllocationReads++;
            return Task.FromResult(ApiResult.Success(Allocations));
        }

        public Task<ApiResult<AllocationCreatedResponse>> CreateAllocationAsync(Guid eventId, CreateAllocationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            AllocateCalls.Add((eventId, request, idempotencyKey));
            return Task.FromResult(ApiResult.Success(new AllocationCreatedResponse { Id = Guid.NewGuid() }));
        }

        public Task<ApiResult> ReleaseAllocationAsync(Guid allocationId, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            ReleaseCalls.Add((allocationId, eTag));
            return Task.FromResult(ApiResult.Success());
        }

        public Task<ApiResult<StockTransferResponse>> PackItemAsync(Guid packingItemId, PackItemContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            PackCalls.Add(new PackCall(packingItemId, request, idempotencyKey));
            return Task.FromResult(PackResults.Count > 0
                ? PackResults.Dequeue()
                : ApiResult.Success(new StockTransferResponse { MovementId = Guid.NewGuid() }));
        }

        public Task<ApiResult> CheckPackingItemAsync(Guid packingItemId, CheckPackingItemContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            CheckCalls.Add(new CheckCall(packingItemId, request, eTag, idempotencyKey));
            return Task.FromResult(CheckResult);
        }

        public Task<ApiResult<StockTransferResponse>> ReturnEventStockAsync(Guid eventId, ReturnStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            ReturnCalls.Add(request);
            return Task.FromResult(ApiResult.Success(new StockTransferResponse { MovementId = Guid.NewGuid() }));
        }

        public Task<ApiResult<PackingListResponse>> GetPackingListAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
