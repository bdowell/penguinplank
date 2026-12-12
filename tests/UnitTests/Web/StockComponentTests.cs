using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Stock;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests of the stock page (requirements 16.3, 16.7, 16.8, 16.9): filters and paging, entry
/// forms, the Owner-only adjustment, cost visibility, server error display, and key reuse on retry.
/// </summary>
public sealed class StockComponentTests : IDisposable
{
    private static readonly Guid s_variantId = Guid.Parse("22222222-2222-2222-2222-111111111111");
    private static readonly Guid s_locationId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid s_movementId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private readonly BunitContext _context = new();
    private readonly FakeInventoryApiClient _inventory = new();

    public StockComponentTests()
    {
        _context.Services.AddSingleton<IInventoryApiClient>(_inventory);
        _context.Services.AddSingleton<ICatalogApiClient>(new FakeCatalogApiClient());
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Render_Staff_HidesAdjustAndCostAsync()
    {
        _inventory.BalancePages.Enqueue(BalancePage(unitCost: 4.5m));

        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent == "Adjust");
        Assert.Contains("SKU-1 (Plank)", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Unit cost", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_Owner_ShowsAdjustAndCostAsync()
    {
        _inventory.BalancePages.Enqueue(BalancePage(unitCost: 4.5m));

        IRenderedComponent<StockPage> page = await RenderAsync("Owner");

        Assert.Contains(page.FindAll("button"), button => button.TextContent == "Adjust");
        Assert.Contains("Unit cost", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_PageSection_IsLeftAlignedWithoutContainerAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        IElement section = page.Find("section.stock-page");
        Assert.DoesNotContain(section.ClassList, name => name.StartsWith("container", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Balances_NarrowLayout_RendersCardsWithAccessibleLabelsAsync()
    {
        _inventory.BalancePages.Enqueue(BalancePage(unitCost: 4.5m));

        IRenderedComponent<StockPage> page = await RenderAsync("Owner");

        // The stacking table becomes one card per balance at narrow widths (CSS-switched); each card is
        // headed by its variant and every value carries the label shown in place of the column header.
        IElement table = page.Find("table[aria-label='Balances']");
        Assert.Contains("table-stack", table.ClassList);
        IElement row = Assert.Single(table.QuerySelectorAll("tbody tr"));
        Assert.Equal("SKU-1 (Plank)", row.QuerySelector("th[scope='row']")?.TextContent.Trim());
        Assert.Equal(
            ["Quantity", "Unit cost", "Total cost"],
            row.QuerySelectorAll("td").Select(cell => cell.GetAttribute("data-label")));
    }

    [Fact]
    public async Task Balances_ApplyFilters_SendsVariantForTheWorkshopAndStartsAtFirstPageAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        page.Find("#balance-filter-variant").Change(s_variantId.ToString());
        page.Find("form[role='search']").Submit();

        InventoryBalanceQuery query = _inventory.BalanceQueries[^1];
        Assert.Equal(s_variantId, query.VariantId);
        Assert.Equal(s_locationId, query.LocationId);
        Assert.Equal(1, query.Paging.Page);
    }

    [Fact]
    public async Task Balances_Initial_ListsOnlyTheWorkshopAndAsksForNoLocationAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        Assert.Equal(s_locationId, _inventory.BalanceQueries[0].LocationId);
        Assert.Empty(page.FindAll("#balance-filter-location"));
    }

    [Fact]
    public async Task Balances_NextPage_RequestsPageTwoWithAppliedFiltersAsync()
    {
        _inventory.BalancePages.Enqueue(BalancePage(totalCount: 45));
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        FindButton(page, "Next page").Click();

        InventoryBalanceQuery query = _inventory.BalanceQueries[^1];
        Assert.Equal(2, query.Paging.Page);
        Assert.Equal(s_locationId, query.LocationId);
    }

    [Fact]
    public async Task Movements_ApplyFilters_SendsTypeAndDateRangeAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        FindButton(page, "Movements").Click();

        page.Find("#movement-filter-type").Change("Transfer");
        page.Find("#movement-filter-from").Change("2026-03-01");
        page.Find("#movement-filter-to").Change("2026-03-31");
        page.Find("form[role='search']").Submit();

        InventoryMovementQuery query = _inventory.MovementQueries[^1];
        Assert.Equal("Transfer", query.MovementType);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), query.FromDate);
        Assert.Equal(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero), query.ToDate);
    }

    [Fact]
    public async Task Receipt_ValidEntry_SendsContractAndShowsSuccessAfterConfirmationAsync()
    {
        _inventory.CommandResults.Enqueue(ApiResult.Success(new StockMovementCreatedResponse { MovementId = s_movementId }));
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        FindButton(page, "Receive").Click();

        FillBasics(page, quantity: "5");
        page.Find("form").Submit();

        CommandCall call = Assert.Single(_inventory.Commands);
        Assert.Equal("Receipt", call.Kind);
        var contract = Assert.IsType<ReceiveStockContract>(call.Request);
        Assert.Equal(s_locationId, contract.LocationId);
        Assert.Equal(5, Assert.Single(contract.Lines).Quantity);
        Assert.Equal("key-1", call.Key);
        Assert.Contains(s_movementId.ToString(), page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Receipt_InvalidEntry_ListsProblemsAndSendsNothingAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        FindButton(page, "Receive").Click();

        page.Find("form").Submit();

        Assert.Contains("Choose a variant.", page.Find("div.alert-danger[role='alert']").TextContent, StringComparison.Ordinal);
        Assert.Empty(_inventory.Commands);
    }

    [Fact]
    public async Task Receipt_ConnectivityLoss_KeepsValuesAndRetryReusesKeyAsync()
    {
        _inventory.CommandResults.Enqueue(ApiResult.Failure<StockMovementCreatedResponse>(Error(ApiErrorKind.Connectivity)));
        _inventory.CommandResults.Enqueue(ApiResult.Success(new StockMovementCreatedResponse { MovementId = s_movementId }));
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        FindButton(page, "Receive").Click();
        FillBasics(page, quantity: "5");

        page.Find("form").Submit();
        Assert.Contains("nothing is queued", page.Markup, StringComparison.Ordinal);
        Assert.Equal("5", page.Find("#entry-quantity").GetAttribute("value"));
        FindButton(page, "Try again").Click();

        Assert.Equal(["key-1", "key-1"], _inventory.Commands.Select(call => call.Key));
        Assert.Contains(s_movementId.ToString(), page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Receipt_ServerRejection_ShowsProblemDetailsAndKeepsValuesAsync()
    {
        var error = new ApiError(ApiErrorKind.Validation, 422, "LocationNotFound", "Unknown location", "Location does not exist.", "ref-9");
        _inventory.CommandResults.Enqueue(ApiResult.Failure<StockMovementCreatedResponse>(error));
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        FindButton(page, "Receive").Click();
        FillBasics(page, quantity: "5");

        page.Find("form").Submit();

        string alert = page.Find("div.alert-danger").TextContent;
        Assert.Contains("Unknown location: Location does not exist.", alert, StringComparison.Ordinal);
        Assert.Contains("ref-9", alert, StringComparison.Ordinal);
        Assert.Equal("5", page.Find("#entry-quantity").GetAttribute("value"));
    }

    [Fact]
    public async Task Render_Entry_OffersNoTransferAndAsksForNoLocationAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Transfer");
        FindButton(page, "Receive").Click();
        Assert.Empty(page.FindAll("#entry-location"));
        Assert.Empty(page.FindAll("#entry-destination"));
    }

    [Theory]
    [InlineData("Damage", "Damage")]
    [InlineData("Donation", "Donation")]
    public async Task Removal_ValidEntry_SendsMovementTypeAsync(string button, string movementType)
    {
        _inventory.CommandResults.Enqueue(ApiResult.Success(new StockMovementCreatedResponse { MovementId = s_movementId }));
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        FindButton(page, button).Click();
        FillBasics(page, quantity: "1");

        page.Find("form").Submit();

        var contract = Assert.IsType<DamageOrDonationContract>(Assert.Single(_inventory.Commands).Request);
        Assert.Equal(movementType, contract.MovementType);
    }

    [Fact]
    public async Task Adjustment_Owner_RequiresReasonAndSendsSignedQuantityAsync()
    {
        _inventory.CommandResults.Enqueue(ApiResult.Success(new StockMovementCreatedResponse { MovementId = s_movementId }));
        IRenderedComponent<StockPage> page = await RenderAsync("Owner");
        FindButton(page, "Adjust").Click();
        FillBasics(page, quantity: null);
        page.Find("#entry-signed-quantity").Change("-2");

        page.Find("form").Submit();
        Assert.Contains("A reason is required for an adjustment.", page.Markup, StringComparison.Ordinal);
        Assert.Empty(_inventory.Commands);

        page.Find("#entry-reason").Input("Recount");
        page.Find("form").Submit();

        var contract = Assert.IsType<AdjustStockContract>(Assert.Single(_inventory.Commands).Request);
        Assert.Equal(-2, contract.SignedQuantity);
        Assert.Equal("Recount", contract.Reason);
    }

    [Fact]
    public async Task Render_StaffAdjustmentForm_RendersNothingAsync()
    {
        await SignInAsync("Staff");

        IRenderedComponent<StockEntryForm> form = _context.Render<StockEntryForm>(parameters => parameters
            .Add(p => p.Kind, PenguinPlank.Web.Stock.StockEntryKind.Adjustment)
            .Add(p => p.Variants, []));

        Assert.Empty(form.FindAll("form"));
    }

    private async Task<IRenderedComponent<StockPage>> RenderAsync(string role)
    {
        await SignInAsync(role);
        return _context.Render<StockPage>();
    }

    private async Task SignInAsync(string role)
    {
        var auth = new FakeAuthApiClient(role);
        var session = new AuthSession(auth);
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);
    }

    private static void FillBasics(IRenderedComponent<StockPage> page, string? quantity)
    {
        page.Find("#entry-variant").Change(s_variantId.ToString());
        if (quantity is not null)
        {
            page.Find("#entry-quantity").Change(quantity);
        }
    }

    private static IElement FindButton(IRenderedComponent<StockPage> page, string text) =>
        page.FindAll("button").First(button => button.TextContent.Trim() == text);

    private static ApiError Error(ApiErrorKind kind) => new(kind, null, null, "title", null, null);

    private static ApiResult<PagedResponse<InventoryBalanceResponse>> BalancePage(decimal? unitCost = null, long totalCount = 1) =>
        ApiResult.Success(new PagedResponse<InventoryBalanceResponse>
        {
            Items =
            [
                new InventoryBalanceResponse
                {
                    BalanceId = Guid.NewGuid(),
                    VariantId = s_variantId,
                    LocationId = s_locationId,
                    Quantity = 7,
                    UnitCost = unitCost,
                    TotalCost = unitCost * 7,
                    ETag = "v1",
                },
            ],
            TotalCount = totalCount,
            PageNumber = 1,
            PageSize = 20,
        });

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed record CommandCall(string Kind, object Request, string? Key);

    private sealed class FakeAuthApiClient(string role) : IAuthApiClient
    {
        public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "a@b.test", Role = role }));
    }

    private sealed class FakeInventoryApiClient : IInventoryApiClient
    {
        public Queue<ApiResult<PagedResponse<InventoryBalanceResponse>>> BalancePages { get; } = new();

        public Queue<ApiResult<StockMovementCreatedResponse>> CommandResults { get; } = new();

        public List<InventoryBalanceQuery> BalanceQueries { get; } = [];

        public List<InventoryMovementQuery> MovementQueries { get; } = [];

        public List<CommandCall> Commands { get; } = [];

        public Task<ApiResult<PagedResponse<InventoryBalanceResponse>>> ListBalancesAsync(InventoryBalanceQuery query, CancellationToken cancellationToken = default)
        {
            BalanceQueries.Add(query);
            return Task.FromResult(BalancePages.Count > 0 ? BalancePages.Dequeue() : BalancePage(totalCount: 0));
        }

        public Task<ApiResult<AvailableStockResponse>> GetAvailableStockAsync(Guid variantId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<WorkshopLocationResponse>> GetWorkshopLocationAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new WorkshopLocationResponse { LocationId = s_locationId }));

        public Task<ApiResult<PagedResponse<InventoryMovementResponse>>> ListMovementsAsync(InventoryMovementQuery query, CancellationToken cancellationToken = default)
        {
            MovementQueries.Add(query);
            return Task.FromResult(ApiResult.Success(new PagedResponse<InventoryMovementResponse>
            {
                Items = [],
                TotalCount = 0,
                PageNumber = 1,
                PageSize = 20,
            }));
        }

        public Task<ApiResult<ItemLookupResponse>> LookupItemAsync(string code, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> ReceiveStockAsync(ReceiveStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            Record("Receipt", request, idempotencyKey);

        public Task<ApiResult<StockMovementCreatedResponse>> TransferStockAsync(TransferStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            Record("Transfer", request, idempotencyKey);

        public Task<ApiResult<StockMovementCreatedResponse>> AdjustStockAsync(AdjustStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            Record("Adjustment", request, idempotencyKey);

        public Task<ApiResult<StockMovementCreatedResponse>> RecordDamageAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            Record("Damage", request, idempotencyKey);

        public Task<ApiResult<StockMovementCreatedResponse>> RecordDonationAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            Record("Donation", request, idempotencyKey);

        private Task<ApiResult<StockMovementCreatedResponse>> Record(string kind, object request, string? key)
        {
            Commands.Add(new CommandCall(kind, request, key));
            return Task.FromResult(CommandResults.Dequeue());
        }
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
                        ETag = "v1",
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

        public Task<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> ListWoodSpeciesAsync(CancellationToken cancellationToken = default) =>

            Task.FromResult(ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>([]));


        public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
