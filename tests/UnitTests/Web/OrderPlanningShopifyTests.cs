using Bunit;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Costing;
namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Shopify orders in Order Planning: reserved units shown apart from available stock, the Needs deadline group, suspected
/// Faire duplicates, review flags, read-only Shopify status and Refresh Shopify.
/// </summary>
public sealed partial class LumberCostingComponentTests
{
    private static readonly DateTimeOffset s_shopifyOrdered = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Shopify_AvailableZeroWithOneReserved_ShowsReservedApartFromPullAndExplainsTheCounts()
    {
        _fulfillment.Stock[_first] = 0;
        ShopifyOrderResponse order = ShopifyOrder("#1001", new DateOnly(2026, 12, 9), ShopifyLine(_first, 1));
        _shopifyOrders.Snapshot = ShopifySnapshot([order], [new ShopifyReservationResponse("Shopify", order.Id, _first, 1)],
            [new ShopifyVariantReservationResponse(_first, 1, 1, 0, 1, 1, [])]);

        IRenderedComponent<OrderPlanning> page = RenderPlanning();

        Assert.Equal(["1", "0", "0"], Cells(page, _first).Take(3).Select(cell => cell.Split(' ')[0]));
        Assert.Equal("1", Reserved(page, _first));
        string detail = Text(page, $"#plan-row-{_first:N}-reserved");
        Assert.Contains("on hand 1, reserved by Shopify orders 1, available 0", detail, StringComparison.Ordinal);
        Assert.Contains("Plus 1 unit reserved in Shopify", Text(page, "#summary-reserved"), StringComparison.Ordinal);
    }

    [Fact]
    public void Shopify_ReservedAndFaireCompeteForStock_FaireUsesOnlyAvailable()
    {
        _fulfillment.Stock[_first] = 1;
        ShopifyOrderResponse order = ShopifyOrder("#1001", new DateOnly(2026, 12, 20), ShopifyLine(_first, 1));
        _shopifyOrders.Snapshot = ShopifySnapshot([order], [new ShopifyReservationResponse("Shopify", order.Id, _first, 1)],
            [new ShopifyVariantReservationResponse(_first, 2, 1, 1, 1, 1, [])]);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 2)));

        // Faire pulls the one available unit and makes one; the Shopify order pulls its reserved unit. Nothing is counted twice.
        Assert.Equal(["3", "1", "1"], Cells(page, _first).Take(3).Select(cell => cell.Split(' ')[0]));
        Assert.Equal("1", Reserved(page, _first));
    }

    [Fact]
    public void Shopify_NoDeadline_IsInTheNeedsDeadlineGroupAndTheOwnerCanSetOne()
    {
        ShopifyOrderResponse order = ShopifyOrder("#1001", null, ShopifyLine(_first, 1));
        _shopifyOrders.Snapshot = ShopifySnapshot([order]);

        IRenderedComponent<OrderPlanning> page = RenderPlanning();

        Assert.Contains("#1001", Text(page, "#needs-deadline"), StringComparison.Ordinal);
        page.Find($"#ship-by-{order.Id:N}").Change("2026-12-18");
        page.Find($"#ship-by-{order.Id:N}").Closest("form")!.Submit();

        Assert.Equal((order.Id, (DateOnly?)new DateOnly(2026, 12, 18)), (_shopifyOrders.ShipBys[0].OrderId, _shopifyOrders.ShipBys[0].ShipBy));
        Assert.Empty(page.FindAll("#needs-deadline"));
        Assert.Contains("planning date you entered", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Shopify_SuspectedFaireDuplicate_IsHeldOutOfThePlanAndCanBeLinked()
    {
        FaireOrderResponse faire = Order("PVS5XPKGAX", s_ship, (_first, 1));
        ShopifyOrderResponse order = ShopifyOrder("#PVS5XPKGAX", null, ShopifyLine(_first, 1)) with
        {
            SuspectedDuplicate = true,
            SuspectedFaireOrderNumber = "PVS5XPKGAX",
            IsPlanned = false,
        };
        _fulfillment.Stock[_first] = 0;
        _shopifyOrders.Snapshot = ShopifySnapshot([order]);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(faire);

        Assert.Equal("1", Cells(page, _first)[0]);
        Assert.Contains("held out of the plan", Text(page, $"#shopify-duplicate-{order.Id:N}"), StringComparison.Ordinal);
        page.Find($"#shopify-link-{order.Id:N}").Click();

        Assert.Equal((faire.Id, "#PVS5XPKGAX"), (_faire.Links[0].OrderId, _faire.Links[0].Reference));
    }

    [Fact]
    public void Shopify_SuspectedDuplicate_MarkedSeparate_JoinsThePlan()
    {
        ShopifyOrderResponse order = ShopifyOrder("#1001", new DateOnly(2026, 12, 9), ShopifyLine(_first, 2)) with
        {
            SuspectedDuplicate = true,
            SuspectedFaireOrderNumber = "1001",
            IsPlanned = false,
        };
        _fulfillment.Stock[_first] = 0;
        _shopifyOrders.Snapshot = ShopifySnapshot([order]);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("1001", s_ship, (_first, 1)));
        page.Find($"#shopify-separate-{order.Id:N}").Click();

        Assert.Equal("Separate", _shopifyOrders.Decisions[0].Decision);
        Assert.Equal("3", Cells(page, _first)[0]);
    }

    [Fact]
    public void Shopify_Order_ShowsShopifyStatusFlagsAndNoLocalMarkShipped()
    {
        ShopifyOrderResponse order = ShopifyOrder("#1001", new DateOnly(2026, 12, 9), ShopifyLine(_first, 1, elsewhere: 2)) with
        {
            FulfillmentStatus = "PARTIALLY_FULFILLED",
            FinancialStatus = "PENDING",
            IsPaymentPending = true,
            Location = "Mixed",
        };
        _shopifyOrders.Snapshot = ShopifySnapshot([order]);

        IRenderedComponent<OrderPlanning> page = RenderPlanning();

        string key = "shopify" + order.Id.ToString("N");
        string status = Text(page, $"#order-{key}-shopify-status");
        Assert.Contains("Partially fulfilled", status, StringComparison.Ordinal);
        Assert.Contains("Payment pending", status, StringComparison.Ordinal);
        Assert.Contains("2 at another location, not planned", status, StringComparison.Ordinal);
        Assert.Empty(page.FindAll($"#order-{key}-shipped"));
        Assert.Contains("Payment is pending in Shopify.", Text(page, $"#shopify-review-{order.Id:N}"), StringComparison.Ordinal);
        Assert.Equal("1", Cells(page, _first)[0]);
    }

    [Fact]
    public void Shopify_RefreshShopify_ReadsInventoryThenOrdersAndPlansTheNewSnapshot()
    {
        _fulfillment.Stock[_first] = 5;
        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 1)));
        _shopifyOrders.OnRefresh = ShopifySnapshot([ShopifyOrder("#1001", new DateOnly(2026, 12, 9), ShopifyLine(_first, 2))]);

        page.Find("#refresh-inventory").Click();

        Assert.Equal("Refresh Shopify", page.Find("#refresh-inventory").TextContent.Trim());
        Assert.Equal(1, _shopifyOrders.Refreshes);
        Assert.Equal("3", Cells(page, _first)[0]);
    }

    [Fact]
    public void Shopify_FailedRefresh_KeepsTheLastSnapshotAndShowsItIsStale()
    {
        ShopifyOrderResponse order = ShopifyOrder("#1001", new DateOnly(2026, 12, 9), ShopifyLine(_first, 1));
        _shopifyOrders.Snapshot = ShopifySnapshot([order]) with
        {
            LastSuccessAtUtc = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero),
            LastAttemptAtUtc = new DateTimeOffset(2026, 12, 5, 11, 0, 0, TimeSpan.Zero),
            LastError = "Shopify could not be reached.",
        };
        _shopifyOrders.RefreshError = new ApiError(ApiErrorKind.Server, 500, "ShopifySyncFailed", "Failed", "Shopify could not be reached.", null);

        IRenderedComponent<OrderPlanning> page = RenderPlanning();
        page.Find("#refresh-inventory").Click();

        Assert.Contains("Shopify could not be reached.", Text(page, "#shopify-orders-error"), StringComparison.Ordinal);
        Assert.Equal("Stale", Text(page, "#shopify-orders-stale"));
        Assert.Contains("Shopify orders:", Text(page, "#inventory-warning"), StringComparison.Ordinal);
        Assert.Equal("1", Cells(page, _first)[0]);
    }

    [Fact]
    public void Shopify_LocationsUnverifiedNote_IsShown()
    {
        _shopifyOrders.Snapshot = ShopifySnapshot([ShopifyOrder("#1001", new DateOnly(2026, 12, 9), ShopifyLine(_first, 1)) with { Location = "Unverified" }]) with
        {
            LastNote = "Fulfillment orders could not be read, so order locations, deadlines and holds are not verified.",
        };

        IRenderedComponent<OrderPlanning> page = RenderPlanning();

        Assert.Contains("not verified", Text(page, "#shopify-orders-note"), StringComparison.Ordinal);
        Assert.Contains("Location not verified", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Shopify_SnapshotCannotBeLoaded_PlansWithoutItAndSaysSo()
    {
        _shopifyOrders.ReadError = new ApiError(ApiErrorKind.Server, 500, null, "Failed", null, null);

        IRenderedComponent<OrderPlanning> page = RenderPlanning(Order("FA-1", s_ship, (_first, 1)));

        Assert.Contains("not in the plan", Text(page, "#shopify-orders-load-error"), StringComparison.Ordinal);
        Assert.Equal("1", Cells(page, _first)[0]);
    }

    private static ShopifyOrdersResponse ShopifySnapshot(
        IReadOnlyList<ShopifyOrderResponse> orders,
        IReadOnlyList<ShopifyReservationResponse>? reservations = null,
        IReadOnlyList<ShopifyVariantReservationResponse>? variants = null) =>
        new(true, null, new DateTimeOffset(2026, 12, 5, 11, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 5, 11, 0, 0, TimeSpan.Zero), null, null,
            orders, reservations ?? [], variants ?? []);

    private static ShopifyOrderLineResponse ShopifyLine(Guid? variant, int atWorkshop, int elsewhere = 0) =>
        new(Guid.NewGuid(), "Bread board", "Cherry", "BB-CH-01", variant, false, variant is null ? null : "Bread Board — Cherry (4/4)", variant is null ? null : "BB-CH-01",
            atWorkshop + elsewhere, atWorkshop, elsewhere, "\"line\"");

    private static ShopifyOrderResponse ShopifyOrder(string name, DateOnly? shopifyShipBy, params ShopifyOrderLineResponse[] lines) =>
        new(Guid.NewGuid(), "gid://shopify/Order/" + name.TrimStart('#'), name, s_shopifyOrdered, shopifyShipBy, null, "PAID", "UNFULFILLED", "Workshop", null,
            false, null, null, false, null, "None", "Open", true, "\"shopify\"", lines, []);
}
