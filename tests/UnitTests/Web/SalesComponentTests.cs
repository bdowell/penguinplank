using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Sales;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests of the sale entry page and the item lookup panel it embeds (requirements 9, 10, 11, 16.6, 16.8, 16.9): lookup
/// input handling, success only after confirmation, key reuse, server error display, returns, and the Owner-only reversal.
/// </summary>
public sealed class SalesComponentTests : IDisposable
{
    private readonly FakeShopifyStockClient _stock = new();
    private static readonly Guid s_variantId = Guid.Parse("22222222-2222-2222-2222-111111111111");
    private static readonly Guid s_locationId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid s_saleId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid s_lineId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private readonly BunitContext _context = new();
    private readonly FakeInventoryApiClient _inventory = new();
    private readonly FakeSalesApiClient _sales = new();

    public SalesComponentTests()
    {
        _context.Services.AddSingleton<IInventoryApiClient>(_inventory);
        _context.Services.AddSingleton<IFulfillmentApiClient>(_stock);
        _context.Services.AddSingleton<ISalesApiClient>(_sales);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
        _context.Services.AddSingleton<TimeProvider>(new FixedTimeProvider());
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Lookup_TypedCodeAndSubmit_ShowsShopifyCountAndSellsNothingAsync()
    {
        _stock.Counts[s_variantId] = 7;
        _inventory.Lookups.Enqueue(ApiResult.Success(FoundItem()));
        IRenderedComponent<ItemLookupPanel> page = await RenderAsync<ItemLookupPanel>("Staff");

        page.Find("#lookup-code").Input("  sku-1  ");
        page.Find("form[role='search']").Submit();

        Assert.Equal(["sku-1"], _inventory.Codes);
        Assert.Contains("In Shopify:", page.Find("#lookup-shopify-stock").TextContent, StringComparison.Ordinal);
        Assert.Contains("7", page.Find("#lookup-shopify-stock").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Table", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent == "Add to sale");
        Assert.Empty(_sales.SaleCalls);
    }

    [Theory]
    [InlineData("SKU-1\n")]
    [InlineData("SKU-1\r")]
    [InlineData("SKU-1\r\n")]
    public async Task Lookup_ScannerInputEndingInLineBreak_LooksUpWithoutAButtonAsync(string scanned)
    {
        _inventory.Lookups.Enqueue(ApiResult.Success(FoundItem()));
        IRenderedComponent<ItemLookupPanel> page = await RenderAsync<ItemLookupPanel>("Staff");

        page.Find("#lookup-code").Input(scanned);

        Assert.Equal(["SKU-1"], _inventory.Codes);
        Assert.Contains("SKU-1 (Plank)", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lookup_InputWithoutTerminator_WaitsForSubmitAsync()
    {
        IRenderedComponent<ItemLookupPanel> page = await RenderAsync<ItemLookupPanel>("Staff");

        page.Find("#lookup-code").Input("SKU-1");

        Assert.Empty(_inventory.Codes);
    }

    [Fact]
    public async Task Lookup_NoMatch_ShowsNotFoundAndKeepsTextAsync()
    {
        _inventory.Lookups.Enqueue(ApiResult.Success(new ItemLookupResponse { Found = false }));
        IRenderedComponent<ItemLookupPanel> page = await RenderAsync<ItemLookupPanel>("Staff");

        page.Find("#lookup-code").Input("nope\r\n");

        Assert.Contains("No item matches \"nope\"", page.Find("div.alert-warning").TextContent, StringComparison.Ordinal);
        Assert.Equal("nope", page.Find("#lookup-code").GetAttribute("value"));
    }

    [Fact]
    public async Task Lookup_ArchivedItem_IsMarkedArchivedAsync()
    {
        _inventory.Lookups.Enqueue(ApiResult.Success(FoundItem(isArchived: true)));
        IRenderedComponent<ItemLookupPanel> page = await RenderAsync<ItemLookupPanel>("Staff");

        page.Find("#lookup-code").Input("SKU-1\n");

        Assert.Contains("Archived", page.Find("span.badge").TextContent, StringComparison.Ordinal);
        Assert.Contains("cannot be sold", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lookup_ConnectivityLoss_ShowsErrorAndRetryLooksUpAgainAsync()
    {
        _inventory.Lookups.Enqueue(ApiResult.Failure<ItemLookupResponse>(Error(ApiErrorKind.Connectivity)));
        _inventory.Lookups.Enqueue(ApiResult.Success(FoundItem()));
        IRenderedComponent<ItemLookupPanel> page = await RenderAsync<ItemLookupPanel>("Staff");

        page.Find("#lookup-code").Input("SKU-1\n");
        Assert.Contains("nothing is queued", page.Markup, StringComparison.Ordinal);
        FindButton(page, "Try again").Click();

        Assert.Equal(["SKU-1", "SKU-1"], _inventory.Codes);
        Assert.NotNull(page.Find("#lookup-shopify-stock"));
    }

    [Fact]
    public async Task Sale_LookedUpItemAddedAndSubmitted_SendsContractAndShowsSuccessAfterConfirmationAsync()
    {
        _inventory.Lookups.Enqueue(ApiResult.Success(FoundItem()));
        _sales.SaleResults.Enqueue(ApiResult.Success(Sale()));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");
        AddLookedUpItem(page);
        Assert.DoesNotContain("Sale recorded", page.Markup, StringComparison.Ordinal);

        page.Find("#sale-payment").Change("Card");
        page.Find("#line-quantity-1").Change("2");
        page.Find("#line-price-1").Change("12.50");
        page.Find("#line-discount-1").Change("1");
        page.Find("#line-tax-1").Change("0.75");
        page.Find("form[aria-label='Sale details']").Submit();

        SaleCall call = Assert.Single(_sales.SaleCalls);
        Assert.Equal("key-1", call.Key);
        Assert.Equal(s_locationId, call.Request.LocationId);
        Assert.Equal("Card", call.Request.PaymentMethod);
        Assert.Equal(new DateOnly(2026, 3, 1), call.Request.SaleDate);
        SaleLineContract line = Assert.Single(call.Request.Lines!);
        Assert.Equal((s_variantId, 2, 12.5m, 1m, 0.75m), (line.VariantId, line.Quantity, line.UnitPrice, line.LineDiscount, line.Tax));
        Assert.Contains("Sale recorded", page.Markup, StringComparison.Ordinal);
        Assert.Contains("24.75 USD", page.Markup, StringComparison.Ordinal);
        Assert.Contains(s_saleId.ToString(), page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("fieldset.sale-line-card"));
    }

    [Fact]
    public async Task Sale_Failure_DoesNotShowSuccessAndKeepsEnteredValuesAsync()
    {
        _inventory.Lookups.Enqueue(ApiResult.Success(FoundItem()));
        _sales.SaleResults.Enqueue(ApiResult.Failure<SaleResponse>(
            new ApiError(ApiErrorKind.Conflict, 409, "InsufficientStock", "Not enough stock", "Only 1 on hand.", "ref-5")));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");
        AddLookedUpItem(page);
        FillSale(page);

        page.Find("form[aria-label='Sale details']").Submit();

        string alert = page.Find("div.alert-danger").TextContent;
        Assert.Contains("not enough stock", alert, StringComparison.Ordinal);
        Assert.Contains("Only 1 on hand.", alert, StringComparison.Ordinal);
        Assert.Contains("ref-5", alert, StringComparison.Ordinal);
        Assert.DoesNotContain("Sale recorded", page.Markup, StringComparison.Ordinal);
        Assert.Equal("12.50", page.Find("#line-price-1").GetAttribute("value"));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent == "Try again");
    }

    [Fact]
    public async Task Sale_ClosedEvent_ShowsPlainExplanationAsync()
    {
        _inventory.Lookups.Enqueue(ApiResult.Success(FoundItem()));
        _sales.SaleResults.Enqueue(ApiResult.Failure<SaleResponse>(
            new ApiError(ApiErrorKind.Conflict, 409, "EventClosed", "Event closed", "The event is closed and accepts no new sales.", null)));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");
        AddLookedUpItem(page);
        FillSale(page);

        page.Find("form[aria-label='Sale details']").Submit();

        Assert.Contains("event is closed", page.Find("div.alert-danger").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Sale recorded", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sale_ConnectivityLoss_RetryReusesKeyAndShowsSuccessOnlyAfterConfirmationAsync()
    {
        _inventory.Lookups.Enqueue(ApiResult.Success(FoundItem()));
        _sales.SaleResults.Enqueue(ApiResult.Failure<SaleResponse>(Error(ApiErrorKind.Connectivity)));
        _sales.SaleResults.Enqueue(ApiResult.Success(Sale()));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");
        AddLookedUpItem(page);
        FillSale(page);

        page.Find("form[aria-label='Sale details']").Submit();
        Assert.DoesNotContain("Sale recorded", page.Markup, StringComparison.Ordinal);
        Assert.Contains("nothing is queued", page.Markup, StringComparison.Ordinal);
        FindButton(page, "Try again").Click();

        Assert.Equal(["key-1", "key-1"], _sales.SaleCalls.Select(call => call.Key));
        Assert.Contains("Sale recorded", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sale_ChangedAfterUnknownOutcome_UsesNewKeyAsync()
    {
        _inventory.Lookups.Enqueue(ApiResult.Success(FoundItem()));
        _sales.SaleResults.Enqueue(ApiResult.Failure<SaleResponse>(Error(ApiErrorKind.Connectivity)));
        _sales.SaleResults.Enqueue(ApiResult.Success(Sale()));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");
        AddLookedUpItem(page);
        FillSale(page);
        page.Find("form[aria-label='Sale details']").Submit();

        page.Find("#line-price-1").Change("13.00");
        page.Find("form[aria-label='Sale details']").Submit();

        Assert.Equal(["key-1", "key-2"], _sales.SaleCalls.Select(call => call.Key));
    }

    [Fact]
    public async Task Sale_InvalidEntry_ListsProblemsAndSendsNothingAsync()
    {
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");

        page.Find("form[aria-label='Sale details']").Submit();

        string alert = page.Find("div.alert-danger[role='alert']").TextContent;
        Assert.Contains("Add at least one item to the sale.", alert, StringComparison.Ordinal);
        Assert.Empty(_sales.SaleCalls);
    }

    [Fact]
    public async Task Sale_ArchivedLookup_OffersNoAddToSaleAsync()
    {
        _inventory.Lookups.Enqueue(ApiResult.Success(FoundItem(isArchived: true)));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");

        page.Find("#lookup-code").Input("SKU-1\n");

        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent == "Add to sale");
    }

    [Fact]
    public async Task Sale_StaffResponseWithCostField_NeverDisplaysCostAsync()
    {
        _inventory.Lookups.Enqueue(ApiResult.Success(FoundItem()));
        _sales.SaleResults.Enqueue(ApiResult.Success(Sale() with { CostSnapshot = 99.99m }));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");
        AddLookedUpItem(page);
        FillSale(page);

        page.Find("form[aria-label='Sale details']").Submit();

        Assert.Contains("Sale recorded", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("99.99", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("cost", page.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("margin", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Return_RestockWithLocation_LoadsSaleAndSendsReturnAsync()
    {
        _sales.Sales[s_saleId] = Sale();
        _sales.ReturnResults.Enqueue(ApiResult.Success(ReturnResponse("Restock")));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");
        LoadReturnSale(page);

        page.Find("#return-line").Change(s_lineId.ToString());
        page.Find("#return-quantity").Change("1");
        page.Find("#return-refund").Change("12.50");
        page.Find("form[aria-label='Return details']").Submit();

        ReturnCall call = Assert.Single(_sales.ReturnCalls);
        Assert.Equal(s_saleId, call.SaleId);
        Assert.Equal((s_lineId, 1, 12.5m, "Restock", s_locationId), (call.Request.SaleLineId, call.Request.Quantity, call.Request.RefundAmount, call.Request.Disposition, call.Request.LocationId));
        Assert.Equal("key-1", call.Key);
        Assert.Contains("Return recorded", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Return_ScrapWithoutReason_SendsNothingUntilReasonGivenAsync()
    {
        _sales.Sales[s_saleId] = Sale();
        _sales.ReturnResults.Enqueue(ApiResult.Success(ReturnResponse("Scrap")));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");
        LoadReturnSale(page);
        page.Find("#return-line").Change(s_lineId.ToString());
        page.Find("#return-refund").Change("0");
        page.Find("#return-disposition").Change("Scrap");

        page.Find("form[aria-label='Return details']").Submit();
        Assert.Contains("A reason is required to scrap a returned item.", page.Find("div.alert-danger[role='alert']").TextContent, StringComparison.Ordinal);
        Assert.Empty(_sales.ReturnCalls);
        Assert.Empty(page.FindAll("#return-location"));

        page.Find("#return-reason").Input("Cracked in transit");
        page.Find("form[aria-label='Return details']").Submit();

        SaleReturnContract request = Assert.Single(_sales.ReturnCalls).Request;
        Assert.Equal("Scrap", request.Disposition);
        Assert.Equal("Cracked in transit", request.Reason);
        Assert.Null(request.LocationId);
    }

    [Fact]
    public async Task Return_ExceedsSoldQuantity_ShowsServerRejectionAsync()
    {
        _sales.Sales[s_saleId] = Sale();
        _sales.ReturnResults.Enqueue(ApiResult.Failure<SaleReturnResponse>(
            new ApiError(ApiErrorKind.Validation, 400, "ReturnExceedsSoldQuantity", "Too many", "Only 2 were sold.", null)));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");
        LoadReturnSale(page);
        page.Find("#return-line").Change(s_lineId.ToString());
        page.Find("#return-refund").Change("1");

        page.Find("form[aria-label='Return details']").Submit();

        Assert.Contains("More was returned than was sold", page.Find("div.alert-danger").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Return recorded", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reversal_Staff_HasNoReverseControlAsync()
    {
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");

        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent == "Reverse sale");
        Assert.Empty(page.FindAll("#reversal-sale-id"));
    }

    [Fact]
    public async Task Reversal_StaffForm_RendersNothingAsync()
    {
        await SignInAsync("Staff");

        IRenderedComponent<ReversalForm> form = _context.Render<ReversalForm>();

        Assert.Empty(form.FindAll("form"));
        Assert.Empty(_sales.ReversalCalls);
    }

    [Fact]
    public async Task Reversal_Owner_SendsReversalAndShowsSuccessAfterConfirmationAsync()
    {
        _sales.ReversalResults.Enqueue(ApiResult.Success(new SaleReversalResponse
        {
            ReversalId = Guid.Parse("88888888-8888-8888-8888-888888888888"),
            SaleId = s_saleId,
            ReversalDate = new DateOnly(2026, 3, 1),
            Amount = 25m,
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
            Lines = [],
        }));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Owner");
        FindButton(page, "Reverse sale").Click();

        page.Find("#reversal-sale-id").Input(s_saleId.ToString());
        page.Find("#reversal-reason").Input("Customer changed mind");
        page.Find("form").Submit();

        ReversalCall call = Assert.Single(_sales.ReversalCalls);
        Assert.Equal(s_saleId, call.SaleId);
        Assert.Equal("Customer changed mind", call.Request.Reason);
        Assert.Contains("Sale reversed", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reversal_AlreadyReversed_ShowsRejectionAndRetryReusesNoKeyAsync()
    {
        _sales.ReversalResults.Enqueue(ApiResult.Failure<SaleReversalResponse>(
            new ApiError(ApiErrorKind.Conflict, 409, "SaleAlreadyReversed", "Already reversed", "Reversed earlier.", null)));
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Owner");
        FindButton(page, "Reverse sale").Click();

        page.Find("#reversal-sale-id").Input(s_saleId.ToString());
        page.Find("form").Submit();

        Assert.Contains("already reversed", page.Find("div.alert-danger").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Sale reversed", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent == "Try again");
    }

    [Fact]
    public async Task Render_SalePage_UsesLabelledControlsAndGroupedSectionsAsync()
    {
        IRenderedComponent<SalesPage> page = await RenderAsync<SalesPage>("Staff");

        Assert.NotNull(page.Find("label[for='lookup-code']"));
        Assert.NotNull(page.Find("label[for='sale-payment']"));
        Assert.NotNull(page.Find("div[role='group'][aria-label='Sales sections']"));
        Assert.Equal("true", FindButton(page, "New sale").GetAttribute("aria-pressed"));
    }

    private static void AddLookedUpItem(IRenderedComponent<SalesPage> page)
    {
        page.Find("#lookup-code").Input("SKU-1\r\n");
        FindButton(page, "Add to sale").Click();
    }

    private static void FillSale(IRenderedComponent<SalesPage> page)
    {
        page.Find("#line-price-1").Change("12.50");
    }

    private static void LoadReturnSale(IRenderedComponent<SalesPage> page)
    {
        FindButton(page, "Return").Click();
        page.Find("#return-sale-id").Input(s_saleId.ToString());
        page.Find("form[aria-label='Find the sale']").Submit();
    }

    private async Task<IRenderedComponent<T>> RenderAsync<T>(string role)
        where T : Microsoft.AspNetCore.Components.IComponent
    {
        await SignInAsync(role);
        return _context.Render<T>();
    }

    private async Task SignInAsync(string role)
    {
        var session = new AuthSession(new FakeAuthApiClient(role));
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);
    }

    private static IElement FindButton<T>(IRenderedComponent<T> page, string text)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        page.FindAll("button").First(button => button.TextContent.Trim() == text);

    private static ApiError Error(ApiErrorKind kind) => new(kind, null, null, "title", null, null);

    private static ItemLookupResponse FoundItem(bool isArchived = false) => new()
    {
        Found = true,
        MatchKind = "Sku",
        VariantId = s_variantId,
        Sku = "SKU-1",
        VariantName = "Plank",
        IsArchived = isArchived,
        OnHand =
        [
            new LookupLocationQuantityResponse { LocationId = s_locationId, LocationName = "Workshop", Quantity = 4 },
            new LookupLocationQuantityResponse { LocationId = Guid.NewGuid(), LocationName = "Table", Quantity = 2 },
        ],
    };

    private static SaleResponse Sale() => new()
    {
        SaleId = s_saleId,
        Channel = "Event",
        SaleDate = new DateOnly(2026, 3, 1),
        Subtotal = 25m,
        DiscountTotal = 1m,
        TaxTotal = 0.75m,
        FeeTotal = 0m,
        GrandTotal = 24.75m,
        CreatedAtUtc = DateTimeOffset.UnixEpoch,
        Lines =
        [
            new SaleLineResponse { SaleLineId = s_lineId, VariantId = s_variantId, Quantity = 2, UnitPrice = 12.5m, LineDiscount = 1m },
        ],
    };

    private static SaleReturnResponse ReturnResponse(string disposition) => new()
    {
        ReturnId = Guid.NewGuid(),
        SaleId = s_saleId,
        SaleLineId = s_lineId,
        ReturnDate = new DateOnly(2026, 3, 1),
        Quantity = 1,
        RefundAmount = 12.5m,
        Disposition = disposition,
        CreatedAtUtc = DateTimeOffset.UnixEpoch,
    };

    private sealed record SaleCall(SaleContract Request, string? Key);

    private sealed record ReturnCall(Guid SaleId, SaleReturnContract Request, string? Key);

    private sealed record ReversalCall(Guid SaleId, SaleReversalContract Request, string? Key);

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class FakeAuthApiClient(string role) : IAuthApiClient
    {
        public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "a@b.test", Role = role }));
    }

    private sealed class FakeSalesApiClient : ISalesApiClient
    {
        public Dictionary<Guid, SaleResponse> Sales { get; } = [];

        public Queue<ApiResult<SaleResponse>> SaleResults { get; } = new();

        public Queue<ApiResult<SaleReturnResponse>> ReturnResults { get; } = new();

        public Queue<ApiResult<SaleReversalResponse>> ReversalResults { get; } = new();

        public List<SaleCall> SaleCalls { get; } = [];

        public List<ReturnCall> ReturnCalls { get; } = [];

        public List<ReversalCall> ReversalCalls { get; } = [];

        public Task<ApiResult<SaleResponse>> GetSaleAsync(Guid saleId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Sales.TryGetValue(saleId, out SaleResponse? sale)
                ? ApiResult.Success(sale)
                : ApiResult.Failure<SaleResponse>(new ApiError(ApiErrorKind.NotFound, 404, "NotFound", "Not found", null, null)));

        public Task<ApiResult<SaleResponse>> RecordSaleAsync(SaleContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            SaleCalls.Add(new SaleCall(request, idempotencyKey));
            return Task.FromResult(SaleResults.Dequeue());
        }

        public Task<ApiResult<SaleReturnResponse>> RecordReturnAsync(Guid saleId, SaleReturnContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            ReturnCalls.Add(new ReturnCall(saleId, request, idempotencyKey));
            return Task.FromResult(ReturnResults.Dequeue());
        }

        public Task<ApiResult<SaleReversalResponse>> ReverseSaleAsync(Guid saleId, SaleReversalContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            ReversalCalls.Add(new ReversalCall(saleId, request, idempotencyKey));
            return Task.FromResult(ReversalResults.Dequeue());
        }
    }

    private sealed class FakeInventoryApiClient : IInventoryApiClient
    {
        public Queue<ApiResult<ItemLookupResponse>> Lookups { get; } = new();

        public List<string> Codes { get; } = [];

        public Task<ApiResult<ItemLookupResponse>> LookupItemAsync(string code, CancellationToken cancellationToken = default)
        {
            Codes.Add(code);
            return Task.FromResult(Lookups.Dequeue());
        }

        public Task<ApiResult<PagedResponse<InventoryBalanceResponse>>> ListBalancesAsync(InventoryBalanceQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<AvailableStockResponse>> GetAvailableStockAsync(Guid variantId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<WorkshopLocationResponse>> GetWorkshopLocationAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new WorkshopLocationResponse { LocationId = s_locationId }));

        public Task<ApiResult<PagedResponse<InventoryMovementResponse>>> ListMovementsAsync(InventoryMovementQuery query, CancellationToken cancellationToken = default) =>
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
}
