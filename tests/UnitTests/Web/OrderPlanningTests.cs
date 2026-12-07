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
using PenguinPlank.Web.Fulfillment;
using PenguinPlank.Web.Pages.Costing;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Order Planning against Shopify stock: per-line Ordered, Available in Shopify, Pull and Make; shared stock allocated by ship
/// date; Stock unknown with its reason; the per-order "already in Shopify" flag; refresh; and pending or partial lumber.
/// </summary>
public sealed partial class LumberCostingComponentTests
{
    private sealed class ShopifyInventoryClient : IShopifyInventoryApiClient
    {
        public ShopifyInventoryUpdateContract? Sent { get; private set; }
        public bool RefreshSucceeded { get; set; } = true;

        public Task<ApiResult<ShopifyInventoryResponse>> GetAsync(Guid connectionId, Guid variantId, CancellationToken cancellationToken) =>
            Task.FromResult(ApiResult.Success(new ShopifyInventoryResponse([new("gid://shopify/Location/1", "Workshop", 4)])));

        public Task<ApiResult<ShopifyInventoryUpdateResponse>> SetAsync(
            Guid connectionId, Guid variantId, ShopifyInventoryUpdateContract request, CancellationToken cancellationToken)
        {
            Sent = request;
            return Task.FromResult(ApiResult.Success(new ShopifyInventoryUpdateResponse(RefreshSucceeded)));
        }
    }

    private static readonly DateOnly s_ship = new(2026, 12, 10);
    private static readonly DateTimeOffset s_synced = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);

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

    private static string RowSelector(Guid variant, string order) =>
        $"#plan-row-{variant:N}-{new string([.. order.Where(char.IsLetterOrDigit)]).ToLowerInvariant()}";

    // Ordered, Available in Shopify, Pull from stock, Make. An unresolved row has Ordered and one merged cell.
    private static string[] Cells(IRenderedComponent<OrderPlanning> page, Guid variant, string order) =>
        [.. page.Find(RowSelector(variant, order)).QuerySelectorAll("td").Select(cell => cell.TextContent.Trim())];

    [Fact]
    public void Plan_SingleImportedOrder_IsSelectedByDefaultWithNumberAndShipDate()
    {
        _fulfillment.Stock[_first] = 5;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-100", s_ship, (_first, 1)));

        Assert.Contains("Order FA-100", page.Find("#plan-heading").TextContent, StringComparison.Ordinal);
        Assert.Contains(Day(s_ship), page.Find("#plan-heading").TextContent, StringComparison.Ordinal);
        Assert.Equal("Plan ready", page.Find("#plan-status").TextContent.Trim());
    }

    [Fact]
    public void Plan_MatchedLine_TitlesTheRowWithProductAndWoodAndKeepsSkuAndShipDateBelow()
    {
        _fulfillment.Stock[_first] = 0;
        var order = new FaireOrderResponse(Guid.NewGuid(), "FA-1", new DateOnly(2026, 12, 2), s_ship,
            [new FaireOrderLineResponse(Guid.NewGuid(), "BB-CH-01", "Bread board", 2, 10, _first, "BB-CH-01 — Cherry / 8\" x 12\"", "\"version\"", "Crumb-Catching Bread Board — Cherry (4/4)")]);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        AngleSharp.Dom.IElement header = page.Find($"{RowSelector(_first, "FA-1")} th");
        AngleSharp.Dom.IElement[] lines = [.. header.Children.Where(child => child.TagName == "DIV")];
        Assert.Equal("Crumb-Catching Bread Board — Cherry (4/4)", lines[0].TextContent.Trim());
        Assert.Contains("BB-CH-01", lines[1].TextContent, StringComparison.Ordinal);
        Assert.Contains($"ships {s_ship:d}", lines[1].TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_TwoLinesOfOneVariantInOneOrder_ShowsBothRowsAndSurvivesARerender()
    {
        _fulfillment.Stock[_first] = 0;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2), (_first, 2)));

        // Equal rows used to share a render key, which crashed the page on the next render.
        page.Find("#filter-make").Click();
        page.Find("#filter-all").Click();

        IReadOnlyList<AngleSharp.Dom.IElement> rows = page.FindAll($"tr[data-variant='{_first:N}']");
        Assert.Equal(2, rows.Count);
        Assert.Equal(2, rows.Select(row => row.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("4", page.Find("#plan-make").TextContent.Trim());
    }

    [Fact]
    public void Plan_ThreeOrderedOneAvailable_ShowsOrderedAvailablePullAndMake()
    {
        _fulfillment.Stock[_first] = 1;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));

        Assert.Equal(["3", "1", "1", "2"], Cells(page, _first, "FA-1"));
        Assert.Equal("Available in Shopify", page.FindAll("#fulfillment-table thead th")[2].TextContent.Trim());
        Assert.Equal("1", page.Find("#plan-pull").TextContent.Trim());
        Assert.Equal("2", page.Find("#plan-make").TextContent.Trim());
    }

    [Fact]
    public void ShopifyUpdate_SetsReviewedLocationAndRefreshesPlan()
    {
        _fulfillment.Stock[_first] = 4;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));
        page.Find($"{RowSelector(_first, "FA-1")} button").Click();
        page.Find($"#shopify-connection-{_first:N}").Change(_connections.ConnectionId.ToString());
        page.Find($"#shopify-quantity-{_first:N}").Change("7");
        page.FindAll($"{RowSelector(_first, "FA-1")} button").Single(button => button.TextContent.Trim() == "Update Shopify").Click();

        Assert.NotNull(_shopifyInventory.Sent);
        Assert.Equal("gid://shopify/Location/1", _shopifyInventory.Sent.LocationId);
        Assert.Equal(4, _shopifyInventory.Sent.ExpectedQuantity);
        Assert.Equal(7, _shopifyInventory.Sent.Quantity);
        Assert.Contains("local inventory refreshed", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ShopifyUpdate_LocalRefreshFails_WarnsPlanMayBeStale()
    {
        _shopifyInventory.RefreshSucceeded = false;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));
        page.Find($"{RowSelector(_first, "FA-1")} button").Click();
        page.Find($"#shopify-connection-{_first:N}").Change(_connections.ConnectionId.ToString());
        page.Find($"#shopify-quantity-{_first:N}").Change("7");
        page.FindAll($"{RowSelector(_first, "FA-1")} button").Single(button => button.TextContent.Trim() == "Update Shopify").Click();

        Assert.NotNull(_shopifyInventory.Sent);
        Assert.Contains("could not be confirmed", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Stock unknown", page.Find(RowSelector(_first, "FA-1")).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_TwoOrdersSameVariant_SumDemandBeforeComparingWithStock()
    {
        FaireOrderResponse late = Order("FA-LATE", new DateOnly(2026, 12, 20), (_first, 2));
        FaireOrderResponse early = Order("FA-EARLY", new DateOnly(2026, 12, 9), (_first, 2));
        _fulfillment.Stock[_first] = 3;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(late, early);

        page.Find($"#faire-order-{late.Id:N}").Change(true);
        page.Find($"#faire-order-{early.Id:N}").Change(true);

        Assert.Equal(["2", "3", "2", "0"], Cells(page, _first, "FA-EARLY"));
        Assert.Equal(["2", "3", "1", "1"], Cells(page, _first, "FA-LATE"));
        Assert.Equal("3", page.Find("#plan-pull").TextContent.Trim());
        Assert.Equal("1", page.Find("#plan-make").TextContent.Trim());
        Assert.NotEmpty(page.FindAll("#allocation-note"));
        Assert.Contains("2 orders", page.Find("#plan-heading").TextContent, StringComparison.Ordinal);
        Assert.Contains(Day(new DateOnly(2026, 12, 9)), page.Find("#plan-heading").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_VerifiedZero_MakesTheFullQuantity()
    {
        _fulfillment.Stock[_first] = 0;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 4)));

        Assert.Equal(["4", "0", "0", "4"], Cells(page, _first, "FA-1"));
        Assert.Equal("Plan ready", page.Find("#plan-status").TextContent.Trim());
    }

    [Theory]
    [InlineData("VariantNotLinked", "not linked to a Shopify variant")]
    [InlineData("NoInventoryRecord", "no inventory record")]
    public void Plan_UnknownStock_ShowsStockUnknownWithTheSpecificReason(string reason, string expected)
    {
        _fulfillment.Reasons[_second] = reason;
        _fulfillment.Stock[_first] = 2;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 1), (_second, 2)));

        AngleSharp.Dom.IElement row = page.Find(RowSelector(_second, "FA-1"));
        Assert.Contains("Stock unknown", row.TextContent, StringComparison.Ordinal);
        Assert.Contains(expected, row.QuerySelector(".stock-reason")!.TextContent, StringComparison.Ordinal);
        Assert.Equal("Needs review", page.Find("#plan-status").TextContent.Trim());
        Assert.Equal("2", page.Find("#plan-unresolved").TextContent.Trim());
        Assert.Equal(["1", "2", "1", "0"], Cells(page, _first, "FA-1"));
    }

    [Fact]
    public void Plan_StockReadFails_ShowsStockUnknownInsteadOfZero()
    {
        _fulfillment.Error = new ApiError(ApiErrorKind.Connectivity, null, null, "error", null, null);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));

        Assert.Contains("could not be read", page.Find(RowSelector(_first, "FA-1")).TextContent, StringComparison.Ordinal);
        Assert.NotEmpty(page.FindAll("#stock-error"));
        Assert.Equal("Needs review", page.Find("#plan-status").TextContent.Trim());
    }

    [Fact]
    public void Plan_UnmatchedLine_LeavesPlanIncompleteWhileMatchedLinesStayActionable()
    {
        _fulfillment.Stock[_first] = 1;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2), (null, 3)));

        Assert.Equal("Needs review", page.Find("#plan-status").TextContent.Trim());
        Assert.Equal(["2", "1", "1", "1"], Cells(page, _first, "FA-1"));
        Assert.Equal("3", page.Find("#plan-unresolved").TextContent.Trim());
        Assert.Contains("Review match", page.Find("#unmatched-lines").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AlreadyInShopify_FlaggedOrder_AsksToReconcileAndSuggestsNoMake()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 3));
        _fulfillment.Stock[_first] = 0;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);
        Assert.Equal(["3", "0", "0", "3"], Cells(page, _first, "FA-1"));

        page.Find($"#faire-order-{order.Id:N}-in-shopify").Change(true);

        string row = page.Find(RowSelector(_first, "FA-1")).TextContent;
        Assert.Contains("Reconcile with Shopify order", row, StringComparison.Ordinal);
        Assert.Equal("0", page.Find("#plan-make").TextContent.Trim());
        Assert.Equal("Needs review", page.Find("#plan-status").TextContent.Trim());
        Assert.NotEmpty(page.FindAll($"#faire-order-{order.Id:N}-reconcile"));
        Assert.Empty(page.FindAll("#overlap-review"));
    }

    [Fact]
    public void AlreadyInShopify_FlagIsPerOrder_OtherOrdersStillUseTheStock()
    {
        FaireOrderResponse flagged = Order("FA-A", new DateOnly(2026, 12, 5), (_first, 2));
        FaireOrderResponse other = Order("FA-B", new DateOnly(2026, 12, 9), (_first, 2));
        _fulfillment.Stock[_first] = 2;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(flagged, other);
        page.Find($"#faire-order-{flagged.Id:N}").Change(true);
        page.Find($"#faire-order-{other.Id:N}").Change(true);

        page.Find($"#faire-order-{flagged.Id:N}-in-shopify").Change(true);

        Assert.Equal(["2", "2", "2", "0"], Cells(page, _first, "FA-B"));
        Assert.Contains("Reconcile with Shopify order", page.Find(RowSelector(_first, "FA-A")).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Filters_PartlyCoveredRow_AppearsUnderBothToMakeAndReadyToPull()
    {
        _fulfillment.Stock[_first] = 1;
        _fulfillment.Stock[_second] = 5;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3), (_second, 1)));

        page.Find("#filter-make").Click();
        Assert.NotEmpty(page.FindAll(RowSelector(_first, "FA-1")));
        Assert.Empty(page.FindAll(RowSelector(_second, "FA-1")));

        page.Find("#filter-pull").Click();
        Assert.NotEmpty(page.FindAll(RowSelector(_first, "FA-1")));
        Assert.NotEmpty(page.FindAll(RowSelector(_second, "FA-1")));
        Assert.Equal("true", page.Find("#filter-pull").GetAttribute("aria-pressed"));
    }

    [Fact]
    public void Plan_Default_ListsShortagesFirst()
    {
        _fulfillment.Stock[_first] = 5;
        _fulfillment.Stock[_second] = 0;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 1), (_second, 4)));

        Assert.Equal(_second.ToString("N"), page.FindAll("#fulfillment-table tbody tr")[0].GetAttribute("data-variant"));
    }

    [Fact]
    public void Open_LatestSyncExists_UsesItWithoutFetchingAndDatesTheCounts()
    {
        _fulfillment.Stock[_first] = 1;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 1)));

        Assert.Equal(0, _import.SyncCalls);
        Assert.Contains(Time(_import.LastSync!.Value), page.Find("#last-sync").TextContent, StringComparison.Ordinal);
        Assert.Contains(Time(s_synced), page.Find("#counts-as-of").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Open_NoSyncYet_FetchesInventoryOnceThenPlans()
    {
        _import.LastSync = null;
        _import.LastSyncAfterSync = s_synced;
        _fulfillment.Stock[_first] = 2;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));

        Assert.Equal(1, _import.SyncCalls);
        Assert.Equal(["3", "2", "2", "1"], Cells(page, _first, "FA-1"));
        Assert.Contains(Time(s_synced), page.Find("#last-sync").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Refresh_Succeeds_RunsTheSyncAndRecalculates()
    {
        _fulfillment.Stock[_first] = 0;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));
        Assert.Equal(["3", "0", "0", "3"], Cells(page, _first, "FA-1"));

        _fulfillment.Stock[_first] = 3;
        page.Find("#refresh-inventory").Click();

        Assert.Equal(1, _import.SyncCalls);
        Assert.Empty(page.FindAll("#refresh-error"));
        Assert.Equal(["3", "3", "3", "0"], Cells(page, _first, "FA-1"));
    }

    [Fact]
    public void Refresh_Fails_ShowsTheErrorAndDatesThePreviousCountsWithoutChangingThem()
    {
        _fulfillment.Stock[_first] = 1;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));
        _import.SyncError = new ApiError(ApiErrorKind.Connectivity, null, null, "error", null, null);
        _fulfillment.Stock[_first] = 99;

        page.Find("#refresh-inventory").Click();

        string error = page.Find("#refresh-error").TextContent;
        Assert.Contains("refresh failed", error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Time(s_synced), error, StringComparison.Ordinal);
        Assert.Contains("not current", error, StringComparison.Ordinal);
        Assert.Equal(["3", "1", "1", "2"], Cells(page, _first, "FA-1"));
    }

    [Fact]
    public void Refresh_FailsWithNoEarlierCounts_SaysStockIsUnknown()
    {
        _import.LastSync = null;
        _import.SyncError = new ApiError(ApiErrorKind.Connectivity, null, null, "error", null, null);
        _fulfillment.Reasons[_first] = "NoInventorySynced";

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));

        Assert.Contains("No earlier Shopify counts", page.Find("#refresh-error").TextContent, StringComparison.Ordinal);
        Assert.Contains("Stock unknown", page.Find(RowSelector(_first, "FA-1")).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_LinkedWorkshop_NamesNoLocationAndShowsReadOnlyNote()
    {
        _fulfillment.Stock[_first] = 1;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 1)));

        Assert.Empty(page.FindAll("#stock-locations"));
        Assert.DoesNotContain("Shopify warehouse", page.Markup, StringComparison.Ordinal);
        Assert.Contains("does not reserve or deduct stock", page.Find("#plan-readonly-note").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Lumber_OnlyConfirmedMakeQuantityIsEstimated()
    {
        _fulfillment.Stock[_first] = 1;
        _costing.RecipeVariants.Add(_first);
        _costing.Estimate = ApiResult.Success(new LumberEstimateResponse
        {
            Requirements = [new() { Wood = "MAPLE", PricePerBoardFoot = 10, BoardFeet = 2, Cost = 20 }],
        });

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));

        Assert.Equal(2, Assert.Single(Assert.Single(_costing.Orders).Items).Quantity);
        Assert.Contains("MAPLE", page.Find("#lumber-table").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#lumber-partial"));
    }

    [Fact]
    public void Lumber_StockUnresolvedAndNothingKnownToMake_SaysEstimatePendingStockCheck()
    {
        _fulfillment.Reasons[_first] = "NoInventoryRecord";

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2)));

        Assert.Equal("Lumber estimate pending stock check.", page.Find("#lumber-pending").TextContent.Trim());
        Assert.Empty(page.FindAll("#lumber-none"));
        Assert.DoesNotContain("Nothing to make yet", page.Markup, StringComparison.Ordinal);
        Assert.Empty(_costing.Orders);
    }

    [Fact]
    public void Lumber_SomeMakeKnownWhileOtherStockIsUnknown_ShowsAPartialEstimate()
    {
        _fulfillment.Stock[_first] = 0;
        _fulfillment.Reasons[_second] = "VariantNotLinked";
        _costing.RecipeVariants.Add(_first);
        _costing.Estimate = ApiResult.Success(new LumberEstimateResponse
        {
            Requirements = [new() { Wood = "MAPLE", PricePerBoardFoot = 10, BoardFeet = 2, Cost = 20 }],
        });

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2), (_second, 1)));

        Assert.Equal(2, Assert.Single(Assert.Single(_costing.Orders).Items).Quantity);
        Assert.Equal("Partial", page.Find("#lumber-partial").TextContent.Trim());
        Assert.StartsWith("Partial estimate", page.Find("#lumber-table caption").TextContent.Trim(), StringComparison.Ordinal);
        Assert.Contains("(partial)", page.Find("#lumber-table tfoot").TextContent, StringComparison.Ordinal);
        Assert.NotEmpty(page.FindAll("#lumber-partial-note"));
    }

    [Fact]
    public void Lumber_FullyCoveredOrder_NeedsNoLumber()
    {
        _fulfillment.Stock[_first] = 2;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2)));

        Assert.NotEmpty(page.FindAll("#lumber-none"));
        Assert.Empty(page.FindAll("#lumber-pending"));
        Assert.Empty(_costing.Orders);
    }

    [Fact]
    public void Lumber_ShortageWithoutRecipe_StaysInToMakeAndIsFlaggedIncomplete()
    {
        _fulfillment.Stock[_first] = 0;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2)));
        page.Find("#filter-make").Click();

        Assert.NotEmpty(page.FindAll(RowSelector(_first, "FA-1")));
        Assert.Contains("Recipe needed for lumber estimate", page.Find("#lumber-missing").TextContent, StringComparison.Ordinal);
        Assert.Equal($"workshop/recipes?variantId={_first:D}", page.Find("#lumber-missing a").GetAttribute("href"));
        Assert.NotEmpty(page.FindAll("#lumber-incomplete"));
        Assert.Empty(_costing.Orders);
    }

    [Fact]
    public void Match_ReviewMatchOnAnUnmatchedLine_MapsItAndRecalculatesThePlan()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (null, 2));
        _fulfillment.Stock[_first] = 2;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);
        Assert.Equal("Needs review", page.Find("#plan-status").TextContent.Trim());

        page.Find("#unmatched-lines button").Click();
        page.Find($"#faire-match-{order.Lines[0].Id:N}").Focus();
        page.Find($"#faire-match-{order.Lines[0].Id:N}-option-{_first:N}").Click();

        Assert.Equal(_first, _faire.MappedVariant);
        Assert.Equal(["2", "2", "2", "0"], Cells(page, _first, "FA-1"));
        Assert.Equal("Plan ready", page.Find("#plan-status").TextContent.Trim());
    }

    [Fact]
    public void Selector_ShowsOrderNumberShipDateUnitsAndMatchStatus()
    {
        IRenderedComponent<OrderPlanning> page = RenderPlanning(
            Order("FA-1", s_ship, (_first, 2), (_second, 3)),
            Order("FA-2", s_ship, (_first, 1), (null, 4)));

        string text = page.Find(".order-selector").TextContent;
        Assert.Contains("Order FA-1", text, StringComparison.Ordinal);
        Assert.Contains("5 units", text, StringComparison.Ordinal);
        Assert.Contains("All lines matched", text, StringComparison.Ordinal);
        Assert.Contains("1 to review", text, StringComparison.Ordinal);
        Assert.Contains("Already entered in Shopify", text, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#fulfillment-plan"));
    }

    [Fact]
    public void Selector_ShowLines_ExposesMatchesAndIsAKeyboardOperableButton()
    {
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 2));
        IRenderedComponent<OrderPlanning> page = RenderPlanning(order, Order("FA-2", s_ship, (_second, 1)));

        AngleSharp.Dom.IElement toggle = page.Find($"#faire-order-{order.Id:N}-details-toggle");
        Assert.Equal("BUTTON", toggle.TagName);
        toggle.Click();

        Assert.Equal("true", page.Find($"#faire-order-{order.Id:N}-details-toggle").GetAttribute("aria-expanded"));
        Assert.Contains("Matched to FIRST", page.Find($"#faire-order-{order.Id:N}-details").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Manual_ItemAddedByHand_JoinsThePlan()
    {
        _fulfillment.Stock[_first] = 0;
        _context.Services.GetRequiredService<PlanningBasket>().Add(_first, "FIRST");
        IRenderedComponent<OrderPlanning> page = RenderPlanning();

        page.Find($"#quantity-{_first:N}").Change("2");

        Assert.Equal(["2", "0", "0", "2"], Cells(page, _first, "Manual"));
        Assert.Contains("Manual items", page.Find("#manual-items").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_UnitsAtAnotherShopifyLocation_AreNotCountedAndTheRowSaysSo()
    {
        _fulfillment.Stock[_first] = 1;
        _fulfillment.Elsewhere[_first] = 2;

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));

        Assert.Equal(["3", "1", "1", "2"], Cells(page, _first, "FA-1"));
        Assert.Contains("2 more outside the workshop", page.Find(RowSelector(_first, "FA-1") + " .elsewhere-note").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_WorkshopNotLinkedToShopify_SaysSoAndSaysToRefresh()
    {
        _fulfillment.WorkshopLinked = false;
        _fulfillment.Reasons[_first] = "WorkshopNotLinkedToShopify";

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));

        Assert.Contains("not linked to Shopify yet", page.Find("#stock-locations").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#stock-locations a"));
        Assert.Contains("Refresh from Shopify to link it", page.Find(RowSelector(_first, "FA-1") + " .stock-reason").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Refresh_ConnectionNotEnabledForAutomaticSync_StillRunsTheManualSync()
    {
        _connections.Enabled = false;
        _fulfillment.Stock[_first] = 0;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));

        _fulfillment.Stock[_first] = 3;
        page.Find("#refresh-inventory").Click();

        Assert.Equal(1, _import.SyncCalls);
        Assert.Empty(page.FindAll("#refresh-error"));
        Assert.Equal(["3", "3", "3", "0"], Cells(page, _first, "FA-1"));
    }

    [Fact]
    public void Open_NoSyncYetAndConnectionNotEnabled_StillFetchesInventoryOnce()
    {
        _connections.Enabled = false;
        _import.LastSync = null;
        _fulfillment.Stock[_first] = 2;

        RenderPlanning(Order("FA-1", s_ship, (_first, 3)));

        Assert.Equal(1, _import.SyncCalls);
    }

    [Fact]
    public void Refresh_ShopifySyncFails_ShowsTheSyncsOwnReason()
    {
        _fulfillment.Stock[_first] = 1;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));
        _import.SyncError = new ApiError(ApiErrorKind.Server, 502, "ShopifySyncFailed", "Shopify sync failed", "No Shopify access token is configured for the connection's credential reference.", "ref-1");

        page.Find("#refresh-inventory").Click();

        string error = page.Find("#refresh-error").TextContent;
        Assert.Contains("No Shopify access token is configured", error, StringComparison.Ordinal);
        Assert.DoesNotContain("unexpected problem", error, StringComparison.Ordinal);
        Assert.Contains("text-break", page.Find("#refresh-error").ClassList);
    }

    [Fact]
    public void Refresh_OtherServerError_KeepsTheGenericMessage()
    {
        _fulfillment.Stock[_first] = 1;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)));
        _import.SyncError = new ApiError(ApiErrorKind.Server, 500, null, "Server error", "System.InvalidOperationException at ...", "ref-2");

        page.Find("#refresh-inventory").Click();

        string error = page.Find("#refresh-error").TextContent;
        Assert.Contains("unexpected problem", error, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", error, StringComparison.Ordinal);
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
        // A variant in Stock has a Shopify count; one in Reasons is unknown for that reason; one in neither has no record.
        public Dictionary<Guid, int> Stock { get; } = [];

        public Dictionary<Guid, string> Reasons { get; } = [];

        // Units Shopify lists at other Shopify locations, which the plan reports but does not count.
        public Dictionary<Guid, int> Elsewhere { get; } = [];

        public bool WorkshopLinked { get; set; } = true;

        public ApiError? Error { get; set; }

        public Task<ApiResult<FulfillmentStockResponse>> GetStockAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default) =>
            Task.FromResult(Error is not null
                ? ApiResult.Failure<FulfillmentStockResponse>(Error)
                : ApiResult.Success(new FulfillmentStockResponse(
                    [new FulfillmentLocationResponse(Guid.NewGuid(), "Shopify warehouse", WorkshopLinked)],
                    [.. variantIds.Select(Item)])));

        private FulfillmentStockItemResponse Item(Guid id) =>
            Stock.TryGetValue(id, out int available)
                ? new FulfillmentStockItemResponse(id, available, null, s_synced, Elsewhere.GetValueOrDefault(id))
                : new FulfillmentStockItemResponse(id, null, Reasons.GetValueOrDefault(id, "NoInventoryRecord"), null);
    }

    private sealed class ConnectionsClient : IIntegrationConnectionsApiClient
    {
        public Guid ConnectionId { get; } = Guid.NewGuid();

        // Real Shopify connections have Enabled off: the flag is for automatic syncing, which is off by design.
        public bool Enabled { get; set; } = true;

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
                    Enabled = Enabled,
                    HasCredential = true,
                    CredentialState = "Usable",
                },
            ]));

        public Task<ApiResult<CreatedResource>> CreateConnectionAsync(RegisterConnectionContract connection, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class ImportClient : IImportApiClient
    {
        // Most tests start from an existing successful sync; set null to test the never-synced path.
        public DateTimeOffset? LastSync { get; set; } = new DateTimeOffset(2026, 12, 4, 16, 0, 0, TimeSpan.Zero);

        // The last successful sync reported after a successful sync, when a test needs it to change.
        public DateTimeOffset? LastSyncAfterSync { get; set; }

        public ApiError? SyncError { get; set; }

        public int SyncCalls { get; private set; }

        public Task<ApiResult<ShopifySyncResponse>> SyncShopifyAsync(Guid connectionId, ShopifySyncContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            SyncCalls++;
            if (SyncError is not null)
            {
                return Task.FromResult(ApiResult.Failure<ShopifySyncResponse>(SyncError));
            }

            LastSync = LastSyncAfterSync ?? LastSync;
            return Task.FromResult(ApiResult.Success(new ShopifySyncResponse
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
