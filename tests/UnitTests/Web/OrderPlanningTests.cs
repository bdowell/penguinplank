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
/// The Order Planning page: the combined plan of every open order and the single-order view of the same allocation, the
/// summary, the lumber shopping list with on-hand and Buy inputs, copy and print, SKU match checks, Shopify links, shipped
/// orders, and that opening or filtering a plan never changes anything.
/// </summary>
public sealed partial class LumberCostingComponentTests
{
    private static readonly DateOnly s_ship = new(2026, 12, 10);
    private static readonly DateTimeOffset s_synced = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);

    private sealed class PlanningClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    }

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

    private FaireOrderResponse Order(string number, DateOnly ship, params (Guid? Variant, int Quantity)[] lines) =>
        new(Guid.NewGuid(), number, new DateOnly(2026, 12, 2), ship,
            [.. lines.Select(line => Line(line.Variant, line.Quantity))], "\"order\"");

    private FaireOrderLineResponse Line(Guid? variant, int quantity, string? sourceSku = null, string? matchedSku = null, Guid? skuVariant = null) =>
        new(
            Guid.NewGuid(),
            sourceSku ?? (variant is null ? null : "SKU-" + variant.Value.ToString("N")[..4]),
            "Board",
            quantity,
            10,
            variant,
            variant is null ? null : (variant == _first ? "FIRST — Cherry / 8\" x 12\"" : "SECOND — Walnut"),
            "\"version\"",
            variant is null ? null : (variant == _first ? "Bread Board — Cherry (4/4)" : "Cheese Board — Walnut (4/4 FAS)"),
            matchedSku ?? (variant is null ? null : "SKU-" + variant.Value.ToString("N")[..4]),
            skuVariant,
            skuVariant is null ? null : "SECOND — Walnut");

    private IRenderedComponent<OrderPlanning> RenderPlanning(params FaireOrderResponse[] orders) => RenderPlanning(null, orders);

    private IRenderedComponent<OrderPlanning> RenderPlanning(Guid? single, params FaireOrderResponse[] orders)
    {
        _faire.Orders = orders;
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        return _context.Render<OrderPlanning>(parameters => parameters.Add(page => page.FaireOrderId, single));
    }

    private static LumberPlanResponse Lumber(params (string Wood, decimal BoardFeet, decimal? Price)[] rows) =>
        new() { Rows = [.. rows.Select(row => new LumberPlanRowContract { Wood = row.Wood, BoardFeet = row.BoardFeet, PricePerBoardFoot = row.Price, PriceSource = row.Price is null ? "Missing" : "WoodType" })] };

    private static string[] Cells(IRenderedComponent<OrderPlanning> page, Guid variant) =>
        [.. page.Find($"#plan-row-{variant:N}").QuerySelectorAll("td").Take(4).Select(cell => cell.TextContent.Trim())];

    private static string Text(IRenderedComponent<OrderPlanning> page, string selector) => page.Find(selector).TextContent.Trim();

    private static string Key(string wood) => Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(wood)).ToLowerInvariant();

    [Fact]
    public void Combined_ThreeOpenOrders_ShowsOnePullListMakeListAndShoppingList()
    {
        _fulfillment.Stock[_first] = 4;
        _fulfillment.Stock[_second] = 0;
        _costing.LumberPlan = Lumber(("Cherry (4/4)", 10m, 6.99m), ("Walnut (4/4 FAS)", 2m, 11.16m));

        IRenderedComponent<OrderPlanning> page = RenderPlanning(
            Order("FA-1", s_ship, (_first, 3)),
            Order("FA-2", s_ship.AddDays(2), (_first, 3)),
            Order("FA-3", s_ship.AddDays(4), (_second, 2)));

        Assert.Contains("All open orders (3)", Text(page, "#plan-heading"), StringComparison.Ordinal);
        Assert.Equal("4 units", Text(page, "#summary-pull"));
        Assert.Equal("4 units", Text(page, "#summary-make"));
        Assert.Equal(["6", "4", "2"], Cells(page, _first).Take(3).Select(cell => cell.Split(' ')[0]));
        LumberOrderContract request = Assert.Single(_costing.PlanRequests);
        Assert.Equal([(_first, 2), (_second, 2)], request.Items.Select(item => (item.VariantId, item.Quantity)).OrderBy(item => item.VariantId == _second));
        Assert.Equal(2, page.FindAll("#lumber-table tbody tr").Count);
        Assert.Equal("Bread Board — Cherry (4/4)", page.Find($"#plan-row-{_first:N} th .fw-semibold").TextContent.Trim());
        Assert.Contains("SKU SKU-", page.Find($"#plan-row-{_first:N} th").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Single_LaterOrder_ShowsItsShareOfTheFullPlanAndAScopedShoppingList()
    {
        _fulfillment.Stock[_first] = 4;
        FaireOrderResponse earlier = Order("FA-1", s_ship, (_first, 3));
        FaireOrderResponse later = Order("FA-2", s_ship.AddDays(2), (_first, 3));

        IRenderedComponent<OrderPlanning> page = RenderPlanning(later.Id, earlier, later);

        Assert.Equal("Faire order FA-2", Text(page, "#order-heading"));
        Assert.Equal("1 unit", Text(page, "#summary-pull"));
        Assert.Equal("2 units", Text(page, "#summary-make"));
        Assert.Equal((_first, 2), Assert.Single(Assert.Single(_costing.PlanRequests).Items) is var item ? (item.VariantId, item.Quantity) : default);
        Assert.Contains("Faire order FA-2", Text(page, "#lumber-scope"), StringComparison.Ordinal);
        Assert.Contains("Scoped to this order", Text(page, "#lumber-scope"), StringComparison.Ordinal);
    }

    [Fact]
    public void Combined_OpenFilterAndExpand_NeverSyncsOrChangesAnything()
    {
        _fulfillment.Stock[_first] = 1;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)), Order("FA-2", s_ship.AddDays(9), (_first, 1)));

        page.Find("#filter-ship-by").Change("2026-12-12");
        page.FindAll($"#plan-row-{_first:N} button").Single(button => button.TextContent.Contains("Show", StringComparison.Ordinal)).Click();

        Assert.Equal(0, _import.SyncCalls);
        Assert.Null(_faire.MappedVariant);
        Assert.Empty(_faire.Links);
        Assert.Empty(_faire.ShippedChanges);
        Assert.Null(_shopifyInventory.Sent);
    }

    [Fact]
    public void Filter_ShipBy_HidesLaterOrdersWithoutChangingTheirAllocation()
    {
        _fulfillment.Stock[_first] = 4;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)), Order("FA-2", s_ship.AddDays(5), (_first, 3)));

        page.Find("#filter-ship-by").Change("2026-12-11");

        Assert.Contains("filtered", Text(page, "#plan-heading"), StringComparison.Ordinal);
        Assert.Equal("3 units", Text(page, "#summary-pull"));
        Assert.Equal("0 units", Text(page, "#summary-make"));
        Assert.Contains("Stock is still shared", Text(page, "#filter-note"), StringComparison.Ordinal);
    }

    [Fact]
    public void Combined_ExpandedRow_ListsItsOrdersChannelsAndQuantities()
    {
        _fulfillment.Stock[_first] = 4;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 3)), Order("FA-2", s_ship.AddDays(2), (_first, 3)));

        page.FindAll($"#plan-row-{_first:N} button").Single(button => button.TextContent.Contains("Show", StringComparison.Ordinal)).Click();

        string[] lines = [.. page.FindAll($"#plan-row-{_first:N}-lines li").Select(line => line.TextContent.Replace("\n", " ", StringComparison.Ordinal))];
        Assert.Equal(2, lines.Length);
        Assert.Contains("Faire", lines[0], StringComparison.Ordinal);
        Assert.Contains("pull 3, make 0", lines[0], StringComparison.Ordinal);
        Assert.Contains("pull 1, make 2", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void ShoppingList_OnHandAndBuyOverride_RecalculateTheEstimate()
    {
        _fulfillment.Stock[_first] = 0;
        _costing.LumberPlan = Lumber(("Cherry (4/4)", 10m, 7m));
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2)));
        string key = Key("Cherry (4/4)");

        Assert.Equal("Unknown", page.Find("#lumber-table tbody td[data-label='Estimated purchase cost']").TextContent.Trim());
        Assert.NotNull(page.Find("#lumber-partial"));
        Assert.Equal("Unknown", Text(page, "#lumber-total"));
        Assert.Equal("Unknown", Text(page, "#summary-lumber"));

        page.Find($"#onhand-{key}").Change("4");
        Assert.Equal("$42.00", Text(page, "#lumber-total"));
        Assert.Equal("$42.00", Text(page, "#summary-lumber"));

        page.Find($"#buy-{key}").Change("8");
        Assert.Equal("$56.00", Text(page, "#lumber-total"));
        Assert.Empty(page.FindAll("#lumber-partial"));
    }

    [Fact]
    public void ShoppingList_AssumeZeroOnHand_BuysTheWholeRequirement()
    {
        _fulfillment.Stock[_first] = 0;
        _costing.LumberPlan = Lumber(("Cherry (4/4)", 10m, 7m));
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2)));

        page.Find("#lumber-assume-zero").Click();

        Assert.Equal("$70.00", Text(page, "#lumber-total"));
        Assert.Equal("0", page.Find($"#onhand-{Key("Cherry (4/4)")}").GetAttribute("value"));
    }

    [Fact]
    public void ShoppingList_MissingRecipeAndPrice_AreVisibleAndThePlanIsPartial()
    {
        _fulfillment.Stock[_first] = 0;
        _fulfillment.Stock[_second] = 0;
        _costing.LumberPlan = Lumber(("Maple", 3m, null)) with { MissingRecipeVariantIds = [_second] };
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2), (_second, 1)));

        Assert.Contains("Missing", page.Find("#lumber-table tbody td[data-label='Price / bd ft']").TextContent, StringComparison.Ordinal);
        Assert.Contains(page.FindAll("#lumber-missing a"), link => link.GetAttribute("href") == $"workshop/recipes?variantId={_second:D}");
        Assert.Contains("No recipe yet", Text(page, "#lumber-gaps"), StringComparison.Ordinal);
        Assert.NotNull(page.Find("#summary-lumber-partial"));
    }

    [Fact]
    public void ShoppingList_CopyAndPrint_UseTheClipboardAndTheBrowserPrint()
    {
        _fulfillment.Stock[_first] = 0;
        _costing.LumberPlan = Lumber(("Cherry (4/4)", 10m, 7m));
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2)));
        page.Find("#lumber-assume-zero").Click();

        page.Find("#lumber-copy").Click();
        page.Find("#lumber-print").Click();

        string text = Assert.IsType<string>(_context.JSInterop.VerifyInvoke("navigator.clipboard.writeText").Arguments[0]);
        Assert.Contains("All open orders (1)", text, StringComparison.Ordinal);
        Assert.Contains("Cherry (4/4): buy 10.0 bd ft", text, StringComparison.Ordinal);
        Assert.Contains("Estimated total: $70.00", text, StringComparison.Ordinal);
        _context.JSInterop.VerifyInvoke("print");
        Assert.Equal("Shopping list copied.", Text(page, "#lumber-copy-status"));
        Assert.Equal(0, _import.SyncCalls);
    }

    [Fact]
    public void SkuMismatch_IsFlaggedLeftOutOfLumberAndCanBeCorrected()
    {
        _fulfillment.Stock[_first] = 0;
        FaireOrderResponse order = new(Guid.NewGuid(), "PVS5XPKGAX", new DateOnly(2026, 12, 2), s_ship,
            [Line(_first, 2, sourceSku: "BB-WAL-01", matchedSku: "BB-CH-01", skuVariant: _second)], "\"order\"");

        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);

        Assert.Contains("Source SKU BB-WAL-01 matched to BB-CH-01: check the match", page.Find($"#plan-row-{_first:N}").TextContent, StringComparison.Ordinal);
        Assert.Equal("2 units need a catalog match check", Text(page, "#summary-match-check"));
        Assert.Empty(_costing.PlanRequests);
        page.FindAll("#plan-orders .match-use-sku")[0].Click();

        Assert.Equal(_second, _faire.MappedVariant);
    }

    [Fact]
    public void SkuMismatch_KeepThisMatch_ConfirmsItAndCountsItsLumber()
    {
        _fulfillment.Stock[_first] = 0;
        FaireOrderLineResponse line = Line(_first, 2, sourceSku: "BB-WAL-01", matchedSku: "BB-CH-01");
        IRenderedComponent<OrderPlanning> page = RenderPlanning(new FaireOrderResponse(Guid.NewGuid(), "A", new DateOnly(2026, 12, 2), s_ship, [line], "\"order\""));

        page.FindAll("#plan-orders .match-keep")[0].Click();

        Assert.Equal([line.Id], _faire.VerifiedLines);
        Assert.Contains(_costing.PlanRequests, request => request.Items.Any(item => item.VariantId == _first && item.Quantity == 2));
        Assert.Contains("(confirmed)", page.Find($"#plan-row-{_first:N}").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ShopifyLink_OldTickIsFlaggedAndSavingALinkReplacesIt()
    {
        _fulfillment.Stock[_first] = 5;
        FaireOrderResponse order = Order("FA-1", s_ship, (_first, 2));
        PlanningBasket basket = _context.Services.GetRequiredService<PlanningBasket>();
        basket.OrdersAlreadyInShopify.Add(order.Id);
        IRenderedComponent<OrderPlanning> page = RenderPlanning(order);
        string key = new([.. OrderSources.FaireKey(order.Id).Where(char.IsLetterOrDigit)]);

        Assert.NotNull(page.Find($"#order-{key}-needs-link"));
        Assert.Contains("needs Shopify link", Text(page, "#summary-unresolved"), StringComparison.Ordinal);
        page.Find($"#order-{key}-shopify-ref").Change("#1042");
        page.Find($"#order-{key}-shopify form").Submit();

        Assert.Equal((order.Id, "#1042"), (_faire.Links[0].OrderId, _faire.Links[0].Reference));
        Assert.DoesNotContain(order.Id, basket.OrdersAlreadyInShopify);
        Assert.Contains("Linked to Shopify order #1042", Text(page, $"#order-{key}-shopify"), StringComparison.Ordinal);
        Assert.Contains("Shopify commitment unverified", Text(page, "#summary-unresolved"), StringComparison.Ordinal);
    }

    [Fact]
    public void LinkedOrder_VerifiedCommitment_PullsItsCommittedUnitsAndOtherOrdersShareAvailable()
    {
        // Shopify reports 2 available after committing 2 to the linked order, so 4 are on the shelf.
        _fulfillment.Stock[_first] = 2;
        FaireOrderResponse linked = Order("HEY5K394NB", s_ship, (_first, 2)) with { ShopifyOrderReference = "#HEY5K394NB" };
        FaireOrderResponse other = Order("FA-2", s_ship.AddDays(1), (_first, 3));
        _fulfillment.Commitments[linked.Id] = new ShopifyOrderCommitmentResponse(linked.Id, true, null, null, [new ShopifyCommittedUnitsResponse(_first, 2, s_synced)]);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(linked, other);
        string key = new([.. OrderSources.FaireKey(linked.Id).Where(char.IsLetterOrDigit)]);

        Assert.Equal("4 units", Text(page, "#summary-pull"));
        Assert.Equal("1 unit", Text(page, "#summary-make"));
        Assert.Empty(page.FindAll("#summary-unresolved"));
        Assert.Contains("counted from the stock Shopify committed", Text(page, $"#order-{key}-commitment"), StringComparison.Ordinal);
        Assert.Equal([linked.Id], Assert.Single(_fulfillment.CommitmentRequests));
        Assert.Contains("Committed to linked orders in Shopify: 2", page.Find($"#plan-row-{_first:N}").TextContent, StringComparison.Ordinal);
    }

    // Regression for BB-CH-01 and BB-WAL-01: ordered 1, Shopify available 0, and the linked order verified with no units that
    // Shopify holds for it. The row must show Pull 0 and Make 1.
    [Fact]
    public void LinkedOrder_AvailableZeroAndNothingCommitted_PullsNoneAndMakesOne()
    {
        _fulfillment.Stock[_first] = 0;
        _fulfillment.Stock[_second] = 0;
        FaireOrderResponse linked = Order("HEY5K394NB", s_ship, (_first, 1), (_second, 1)) with { ShopifyOrderReference = "#HEY5K394NB" };
        _fulfillment.Commitments[linked.Id] = new ShopifyOrderCommitmentResponse(linked.Id, true, null, null, []);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(linked.Id, linked);

        Assert.Equal(["1", "0", "1"], Cells(page, _first).Take(3).Select(cell => cell.Split(' ')[0]));
        Assert.Equal(["1", "0", "1"], Cells(page, _second).Take(3).Select(cell => cell.Split(' ')[0]));
        Assert.Equal("0 units", Text(page, "#summary-pull"));
        Assert.Equal("2 units", Text(page, "#summary-make"));
        Assert.Empty(page.FindAll(".stock-committed"));
    }

    [Fact]
    public void LinkedOrder_AvailableZeroWithAVerifiedCommitment_ShowsTheCommittedUnitSeparately()
    {
        _fulfillment.Stock[_first] = 0;
        FaireOrderResponse linked = Order("HEY5K394NB", s_ship, (_first, 1)) with { ShopifyOrderReference = "#HEY5K394NB" };
        _fulfillment.Commitments[linked.Id] = new ShopifyOrderCommitmentResponse(linked.Id, true, null, null, [new ShopifyCommittedUnitsResponse(_first, 1, s_synced)]);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(linked.Id, linked);

        string row = page.Find($"#plan-row-{_first:N}").TextContent;
        Assert.Contains("Shopify available: 0", row, StringComparison.Ordinal);
        Assert.Contains("Committed to this order in Shopify: 1", row, StringComparison.Ordinal);
        Assert.Equal(["1", "1", "0"], Cells(page, _first).Take(3).Select(cell => cell.Split(' ')[0]));
    }

    [Fact]
    public void LinkedOrder_CommitmentFromAnotherSync_PullsNothingFromIt()
    {
        _fulfillment.Stock[_first] = 0;
        FaireOrderResponse linked = Order("HEY5K394NB", s_ship, (_first, 1)) with { ShopifyOrderReference = "#HEY5K394NB" };
        _fulfillment.Commitments[linked.Id] = new ShopifyOrderCommitmentResponse(linked.Id, true, null, null, [new ShopifyCommittedUnitsResponse(_first, 1, s_synced.AddHours(-1))]);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(linked.Id, linked);

        Assert.Equal("0 units", Text(page, "#summary-pull"));
        Assert.Contains("Inventory changed while the plan was read", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void RefreshInventory_AvailableDropsFromOneToZero_RemovesTheEarlierPull()
    {
        _fulfillment.Stock[_first] = 1;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 1)));
        Assert.Equal("1 unit", Text(page, "#summary-pull"));

        _fulfillment.Stock[_first] = 0;
        page.Find("#refresh-inventory").Click();

        Assert.Equal("0 units", Text(page, "#summary-pull"));
        Assert.Equal("1 unit", Text(page, "#summary-make"));
    }

    [Fact]
    public void LinkedOrder_CommitmentCannotBeRead_StaysUnknownAndSaysWhy()
    {
        _fulfillment.Stock[_first] = 2;
        FaireOrderResponse linked = Order("HEY5K394NB", s_ship, (_first, 2)) with { ShopifyOrderReference = "#HEY5K394NB" };

        IRenderedComponent<OrderPlanning> page = RenderPlanning(linked);
        string key = new([.. OrderSources.FaireKey(linked.Id).Where(char.IsLetterOrDigit)]);

        Assert.Equal("0 units", Text(page, "#summary-pull"));
        Assert.Contains("Shopify commitment unverified", Text(page, "#summary-unresolved"), StringComparison.Ordinal);
        Assert.Contains("Shopify did not allow reading orders.", Text(page, $"#order-{key}-commitment"), StringComparison.Ordinal);
        Assert.Contains("Shopify did not allow reading orders.", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void LinkedOrder_CommitmentRequestFails_StaysUnknownWithAWarning()
    {
        _fulfillment.Stock[_first] = 2;
        _fulfillment.CommitmentError = new ApiError(ApiErrorKind.Server, 500, null, "Failed", null, null);
        FaireOrderResponse linked = Order("HEY5K394NB", s_ship, (_first, 2)) with { ShopifyOrderReference = "#HEY5K394NB" };

        IRenderedComponent<OrderPlanning> page = RenderPlanning(linked);

        Assert.Equal("0 units", Text(page, "#summary-pull"));
        Assert.Contains("The linked Shopify orders could not be read", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void NoLinkedOrders_DoesNotAskShopifyForCommitments()
    {
        _fulfillment.Stock[_first] = 2;

        RenderPlanning(Order("FA-1", s_ship, (_first, 1)));

        Assert.Empty(_fulfillment.CommitmentRequests);
    }

    [Fact]
    public void MarkShipped_RemovesTheOrderFromTheOpenPlanAndItCanBeReopened()
    {
        _fulfillment.Stock[_first] = 0;
        FaireOrderResponse shipped = Order("FA-1", s_ship, (_first, 2));
        FaireOrderResponse open = Order("FA-2", s_ship, (_first, 1));
        IRenderedComponent<OrderPlanning> page = RenderPlanning(shipped, open);
        string key = new([.. OrderSources.FaireKey(shipped.Id).Where(char.IsLetterOrDigit)]);

        page.Find($"#order-{key}-shipped").Click();

        Assert.Equal((shipped.Id, true), Assert.Single(_faire.ShippedChanges));
        Assert.Equal("1 unit", Text(page, "#summary-make"));
        Assert.NotNull(page.Find("#shipped-orders"));
    }

    [Fact]
    public void Inventory_StatusRowShowsLocationAndSyncAndRefreshRunsTheSync()
    {
        _fulfillment.Stock[_first] = 1;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 1)));

        Assert.Equal("Shopify warehouse", Text(page, "#stock-location"));
        Assert.Equal(PlanText.SyncTime(_import.LastSync), Text(page, "#last-sync"));
        Assert.Empty(page.FindAll("#inventory-stale"));
        page.Find("#refresh-inventory").Click();

        Assert.Equal(1, _import.SyncCalls);
    }

    [Fact]
    public void Inventory_NeverSyncedAndUnknownCounts_AreSurfaced()
    {
        _import.LastSync = null;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2)));

        Assert.Equal("Never synced", Text(page, "#inventory-stale"));
        Assert.Contains("Shopify available: Unknown", page.Find($"#plan-row-{_first:N}").TextContent, StringComparison.Ordinal);
        Assert.Equal("Plus 2 units with Unknown stock", Text(page, "#summary-pull-unknown"));
        Assert.Equal(0, _import.SyncCalls);
    }

    [Fact]
    public void InventoryAdjustment_LivesInTheRowActionMenu()
    {
        _fulfillment.Stock[_first] = 1;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 1)));

        Assert.Contains(page.FindAll($"#plan-row-{_first:N} details.row-actions button"), button => button.TextContent.Contains("Update Shopify quantity", StringComparison.Ordinal));
    }

    [Fact]
    public void Sources_ReportFaireSupportedAndShopifyAndEtsyNotConnected()
    {
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 1)));

        string sources = Text(page, "#order-sources");
        Assert.Contains("Faire: supported", sources, StringComparison.Ordinal);
        Assert.Contains("Shopify: not connected", sources, StringComparison.Ordinal);
        Assert.Contains("Etsy: not connected", sources, StringComparison.Ordinal);
        Assert.True(page.Find("#filter-channel-etsy").HasAttribute("disabled"));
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

        // What the commitment read returns for each linked order; an order not listed comes back unverified.
        public Dictionary<Guid, ShopifyOrderCommitmentResponse> Commitments { get; } = [];

        public ApiError? CommitmentError { get; set; }

        public List<IReadOnlyCollection<Guid>> CommitmentRequests { get; } = [];

        public Task<ApiResult<ShopifyCommitmentsResponse>> GetShopifyCommitmentsAsync(IReadOnlyCollection<Guid> faireOrderIds, CancellationToken cancellationToken = default)
        {
            CommitmentRequests.Add(faireOrderIds);
            return Task.FromResult(CommitmentError is not null
                ? ApiResult.Failure<ShopifyCommitmentsResponse>(CommitmentError)
                : ApiResult.Success(new ShopifyCommitmentsResponse([.. faireOrderIds.Select(id => Commitments.TryGetValue(id, out ShopifyOrderCommitmentResponse? known)
                    ? known
                    : new ShopifyOrderCommitmentResponse(id, false, "ReadFailed", "Shopify did not allow reading orders.", []))])));
        }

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
