using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.CatalogImport;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Contracts.Integrations;
using PenguinPlank.Contracts.ShopifySync;
using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Costing;

namespace PenguinPlank.UnitTests.Web;

/// <summary>The fulfillment-first Order planning screen: pull/make split, review states, refresh and lumber.</summary>
public sealed partial class LumberCostingComponentTests
{
    private static readonly DateOnly s_ship = new(2026, 12, 10);

    private FaireOrderResponse Order(string number, DateOnly ship, params (Guid? Variant, int Quantity)[] lines) =>
        new(Guid.NewGuid(), number, new DateOnly(2026, 12, 2), ship,
            [.. lines.Select(line => new FaireOrderLineResponse(
                Guid.NewGuid(), line.Variant is null ? null : "SKU-" + line.Variant.Value.ToString("N")[..4], "Board", line.Quantity, 10, line.Variant,
                line.Variant is null ? null : (line.Variant == _first ? "FIRST" : "SECOND"), "\"version\""))]);

    private IRenderedComponent<OrderPlanning> RenderPlanning(params FaireOrderResponse[] orders)
    {
        _faire.Orders = orders;
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        return _context.Render<OrderPlanning>();
    }

    private static string Day(DateOnly date) => date.ToString("d", CultureInfo.CurrentCulture);

    private static string Time(DateTimeOffset value) => value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    private static string[] Cells(IRenderedComponent<OrderPlanning> page, Guid variant) =>
        [.. page.Find($"#plan-row-{variant:N}").QuerySelectorAll("td").Select(cell => cell.TextContent.Trim())];

    private static void SelectBoth(IRenderedComponent<OrderPlanning> page, FaireOrderResponse a, FaireOrderResponse b)
    {
        page.Find($"#faire-order-{a.Id:N}").Change(true);
        page.Find($"#faire-order-{b.Id:N}").Change(true);
    }

    [Fact]
    public void Plan_SingleImportedOrder_IsSelectedByDefaultWithNumberAndShipDate()
    {
        FaireOrderResponse order = Order("FA-100", s_ship, (_first, 1));
        _fulfillment.Stock[_first] = 5;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        Assert.Contains("Order FA-100", page.Find("#plan-heading").TextContent, StringComparison.Ordinal);
        Assert.Contains(Day(s_ship), page.Find("#plan-heading").TextContent, StringComparison.Ordinal);
        Assert.Equal("Complete", page.Find("#plan-status").TextContent.Trim());
    }

    [Fact]
    public void Plan_ThreeOrderedOneAvailable_PullsOneAndMakesTwo()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 3));
        _fulfillment.Stock[_first] = 1;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        Assert.Equal(["3", "1", "2"], Cells(page, _first));
        Assert.Equal("1", page.Find("#plan-pull").TextContent.Trim());
        Assert.Equal("2", page.Find("#plan-make").TextContent.Trim());
    }

    [Fact]
    public void Plan_TwoOrdersSameVariant_SumDemandBeforeComparingWithStock()
    {
        FaireOrderResponse a = Order("FA-1", new DateOnly(2026, 12, 12), (_first, 2));
        FaireOrderResponse b = Order("FA-2", new DateOnly(2026, 12, 9), (_first, 2));
        _fulfillment.Stock[_first] = 3;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(a, b);
        SelectBoth(page, a, b);

        Assert.Equal(["4", "3", "1"], Cells(page, _first));
        Assert.Contains("2 orders", page.Find("#plan-heading").TextContent, StringComparison.Ordinal);
        Assert.Contains(Day(new DateOnly(2026, 12, 9)), page.Find("#plan-heading").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_VerifiedZeroStock_MakesEverythingWhileUnknownStockSaysCheckStock()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 4), (_second, 2));
        _fulfillment.Stock[_first] = 0;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        Assert.Equal(["4", "0", "4"], Cells(page, _first));
        Assert.Contains("Check stock", page.Find($"#plan-row-{_second:N}").TextContent, StringComparison.Ordinal);
        Assert.Equal("Incomplete", page.Find("#plan-status").TextContent.Trim());
        Assert.Equal("2", page.Find("#plan-unresolved").TextContent.Trim());
        Assert.Equal("4", page.Find("#plan-make").TextContent.Trim());
    }

    [Fact]
    public void Plan_UnmatchedLine_LeavesPlanIncompleteWhileMatchedLinesStayActionable()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 2), (null, 3));
        _fulfillment.Stock[_first] = 1;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        Assert.Equal("Incomplete", page.Find("#plan-status").TextContent.Trim());
        Assert.Equal(["2", "1", "1"], Cells(page, _first));
        Assert.Equal("3", page.Find("#plan-unresolved").TextContent.Trim());
        Assert.Equal("5", page.Find("#plan-ordered").TextContent.Trim());
        Assert.Contains("Review match", page.Find("#unmatched-lines").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Filters_PartlyCoveredRow_AppearsUnderBothToMakeAndReadyToPull()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 3), (_second, 1));
        _fulfillment.Stock[_first] = 1;
        _fulfillment.Stock[_second] = 5;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        page.Find("#filter-make").Click();
        Assert.NotEmpty(page.FindAll($"#plan-row-{_first:N}"));
        Assert.Empty(page.FindAll($"#plan-row-{_second:N}"));

        page.Find("#filter-pull").Click();
        Assert.NotEmpty(page.FindAll($"#plan-row-{_first:N}"));
        Assert.NotEmpty(page.FindAll($"#plan-row-{_second:N}"));
        Assert.Equal("true", page.Find("#filter-pull").GetAttribute("aria-pressed"));
    }

    [Fact]
    public void Plan_Default_ListsShortagesFirst()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 1), (_second, 4));
        _fulfillment.Stock[_first] = 5;
        _fulfillment.Stock[_second] = 0;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        string? firstRow = page.FindAll("#fulfillment-table tbody tr")[0].Id;
        Assert.Equal($"plan-row-{_second:N}", firstRow);
    }

    [Fact]
    public void Lumber_OnlyConfirmedMakeQuantityIsEstimated()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 3));
        _fulfillment.Stock[_first] = 1;
        _costing.RecipeVariants.Add(_first);
        _costing.Estimate = ApiResult.Success(new LumberEstimateResponse
        {
            Requirements = [new() { Wood = "MAPLE", PricePerBoardFoot = 10, BoardFeet = 2, Cost = 20 }],
        });

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        LumberOrderLineContract sent = Assert.Single(Assert.Single(_costing.Orders).Items);
        Assert.Equal(2, sent.Quantity);
        Assert.Contains("MAPLE", page.Find("#lumber-table").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#lumber-incomplete"));
    }

    [Fact]
    public void Lumber_ShortageWithoutRecipe_StaysInToMakeAndIsFlaggedIncomplete()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 2));
        _fulfillment.Stock[_first] = 0;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);
        page.Find("#filter-make").Click();

        Assert.NotEmpty(page.FindAll($"#plan-row-{_first:N}"));
        Assert.Contains("Recipe needed for lumber estimate", page.Find("#lumber-missing").TextContent, StringComparison.Ordinal);
        Assert.Equal($"workshop/recipes?variantId={_first:D}", page.Find("#lumber-missing a").GetAttribute("href"));
        Assert.NotEmpty(page.FindAll("#lumber-incomplete"));
        Assert.Empty(_costing.Orders);
    }

    [Fact]
    public void Lumber_FullyCoveredOrder_NeedsNoLumber()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 2));
        _fulfillment.Stock[_first] = 2;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        Assert.NotEmpty(page.FindAll("#lumber-none"));
        Assert.Empty(_costing.Orders);
    }

    [Fact]
    public void Refresh_Fails_ShowsCachedQuantitiesTimestampAndTheFailure()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 3));
        _fulfillment.Stock[_first] = 1;
        _import.LastSync = new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
        _import.SyncError = new ApiError(ApiErrorKind.Connectivity, null, null, "error", null, null);
        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        page.Find("#refresh-inventory").Click();

        string error = page.Find("#refresh-error").TextContent;
        Assert.Contains("refresh failed", error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cached", error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Time(_import.LastSync!.Value), error, StringComparison.Ordinal);
        Assert.Equal(["3", "1", "2"], Cells(page, _first));
    }

    [Fact]
    public void Refresh_Succeeds_RunsTheSyncAndReloadsQuantities()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 3));
        _fulfillment.Stock[_first] = 0;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);
        Assert.Equal(["3", "0", "3"], Cells(page, _first));

        _fulfillment.Stock[_first] = 3;
        page.Find("#refresh-inventory").Click();

        Assert.Equal(1, _import.SyncCalls);
        Assert.Empty(page.FindAll("#refresh-error"));
        Assert.Equal(["3", "3", "0"], Cells(page, _first));
    }

    [Fact]
    public void Plan_StockUnavailable_ShowsCheckStockInsteadOfZero()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 3));
        _fulfillment.Error = new ApiError(ApiErrorKind.Connectivity, null, null, "error", null, null);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        Assert.Contains("Check stock", page.Find($"#plan-row-{_first:N}").TextContent, StringComparison.Ordinal);
        Assert.NotEmpty(page.FindAll("#stock-error"));
        Assert.Equal("Incomplete", page.Find("#plan-status").TextContent.Trim());
    }

    [Fact]
    public void Plan_ShowsLocationsLastSyncReadOnlyNoteAndOverlapReview()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 1));
        _fulfillment.Stock[_first] = 1;
        _import.LastSync = new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        Assert.Contains("Shopify warehouse", page.Find("#stock-locations").TextContent, StringComparison.Ordinal);
        Assert.Contains(Time(_import.LastSync!.Value), page.Find("#last-sync").TextContent, StringComparison.Ordinal);
        Assert.Contains("does not reserve or deduct stock", page.Find("#plan-readonly-note").TextContent, StringComparison.Ordinal);
        Assert.Contains("cannot tell whether", page.Find("#overlap-review").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Match_ReviewMatchOnAnUnmatchedLine_MapsItAndRecalculatesThePlan()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (null, 2));
        _fulfillment.Stock[_first] = 2;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);
        Assert.Equal("Incomplete", page.Find("#plan-status").TextContent.Trim());

        page.Find("#unmatched-lines button").Click();
        page.Find($"#faire-match-{order.Lines[0].Id:N}").Focus();
        page.Find($"#faire-match-{order.Lines[0].Id:N}-option-{_first:N}").Click();

        Assert.Equal(_first, _faire.MappedVariant);
        Assert.Equal(["2", "2", "0"], Cells(page, _first));
        Assert.Equal("Complete", page.Find("#plan-status").TextContent.Trim());
    }

    [Fact]
    public void Selector_ShowsOrderNumberShipDateUnitsAndMatchStatus()
    {
        FaireOrderResponse matched = Order("FA-1", s_ship, (_first, 2), (_second, 3));
        FaireOrderResponse partial = Order("FA-2", s_ship, (_first, 1), (null, 4));

        IRenderedComponent<OrderPlanning> page = RenderPlanning(matched, partial);

        string text = page.Find(".order-selector").TextContent;
        Assert.Contains("Order FA-1", text, StringComparison.Ordinal);
        Assert.Contains("5 units", text, StringComparison.Ordinal);
        Assert.Contains("All lines matched", text, StringComparison.Ordinal);
        Assert.Contains("1 to review", text, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#fulfillment-plan"));
    }

    [Fact]
    public void Selector_ShowLines_ExposesMatchesAndIsAKeyboardOperableButton()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 2));
        IRenderedComponent<OrderPlanning> page = RenderPlanning(order, Order("FA-2", s_ship, (_second, 1)));

        AngleSharp.Dom.IElement toggle = page.Find($"#faire-order-{order.Id:N}-details-toggle");
        Assert.Equal("BUTTON", toggle.TagName);
        Assert.Equal("false", toggle.GetAttribute("aria-expanded"));
        toggle.Click();

        Assert.Equal("true", page.Find($"#faire-order-{order.Id:N}-details-toggle").GetAttribute("aria-expanded"));
        Assert.Contains("Matched to FIRST", page.Find($"#faire-order-{order.Id:N}-details").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Manual_ItemAddedByHand_JoinsThePlan()
    {
        _fulfillment.Stock[_first] = 0;
        _context.Services.GetRequiredService<PenguinPlank.Web.Fulfillment.PlanningBasket>().Add(_first, "FIRST");
        IRenderedComponent<OrderPlanning> page = RenderPlanning();
        page.Find($"#quantity-{_first:N}").Change("2");

        Assert.Equal(["2", "0", "2"], Cells(page, _first));
        Assert.Contains("Manual items", page.Find("#manual-items").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Import_ActionIsBehindAButtonUntilOpened()
    {
        IRenderedComponent<OrderPlanning> page = RenderPlanning();
        Assert.Empty(page.FindAll("#faire-upload"));

        page.Find("#import-faire-toggle").Click();

        Assert.NotEmpty(page.FindAll("#faire-upload"));
        Assert.Equal("true", page.Find("#import-faire-toggle").GetAttribute("aria-expanded"));
    }

    private sealed class FulfillmentClient : IFulfillmentApiClient
    {
        public Dictionary<Guid, int?> Stock { get; } = [];

        public ApiError? Error { get; set; }

        public Task<ApiResult<FulfillmentStockResponse>> GetStockAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default) =>
            Task.FromResult(Error is not null
                ? ApiResult.Failure<FulfillmentStockResponse>(Error)
                : ApiResult.Success(new FulfillmentStockResponse(
                    [new FulfillmentLocationResponse(Guid.NewGuid(), "Shopify warehouse")],
                    [.. variantIds.Select(id => new FulfillmentStockItemResponse(id, Stock.GetValueOrDefault(id)))])));
    }

    private sealed class ConnectionsClient : IIntegrationConnectionsApiClient
    {
        public Guid ConnectionId { get; } = Guid.NewGuid();

        public Task<ApiResult<IReadOnlyList<ConnectionResponse>>> ListConnectionsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success<IReadOnlyList<ConnectionResponse>>(
            [
                new ConnectionResponse
                {
                    Id = ConnectionId,
                    Platform = "Shopify",
                    Account = "shop.example",
                    Scopes = "read_products",
                    ApiVersion = "2025-01",
                    EnabledCapabilities = "Catalog",
                    SyncDirection = "Inbound",
                    Health = "Healthy",
                    Enabled = true,
                    HasCredential = true,
                    CredentialState = "Usable",
                },
            ]));

        public Task<ApiResult<CreatedResource>> CreateConnectionAsync(RegisterConnectionContract connection, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class ImportClient : IImportApiClient
    {
        public DateTimeOffset? LastSync { get; set; }

        public ApiError? SyncError { get; set; }

        public int SyncCalls { get; private set; }

        public Task<ApiResult<ShopifySyncResponse>> SyncShopifyAsync(Guid connectionId, ShopifySyncContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            SyncCalls++;
            return Task.FromResult(SyncError is not null
                ? ApiResult.Failure<ShopifySyncResponse>(SyncError)
                : ApiResult.Success(new ShopifySyncResponse
                {
                    PreviewId = Guid.NewGuid(),
                    ProductsFetched = 0,
                    VariantsFetched = 0,
                    VariantsLinked = 0,
                    StockLevelsUpdated = 0,
                    VariantsAwaitingImport = 0,
                    SerializedVariantsSkipped = 0,
                    FailedCount = 0,
                    LastSuccessfulSyncUtc = LastSync,
                }));
        }

        public Task<ApiResult<ShopifySyncStatusResponse>> GetShopifySyncStatusAsync(Guid connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new ShopifySyncStatusResponse { ConnectionId = connectionId, LastSuccessfulSyncUtc = LastSync }));

        public Task<ApiResult<ImportPreviewResponse>> CreatePreviewAsync(byte[] csvBytes, ImportPreviewUploadOptions options, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<ImportPreviewResponse>> GetPreviewAsync(Guid previewId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<PagedResponse<ImportPreviewRowResponse>>> ListRowsAsync(Guid previewId, ImportRowsQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<ImportPreviewResponse>> UpdateDecisionsAsync(Guid previewId, ImportDecisionsContract decisions, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<string>> GetReportAsync(Guid previewId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<ImportRunResponse>> ApplyAsync(Guid previewId, ApplyImportContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<ImportRunResponse>> GetRunAsync(Guid runId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
