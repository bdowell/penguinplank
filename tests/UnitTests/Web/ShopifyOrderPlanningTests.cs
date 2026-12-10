using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Web.Fulfillment;
namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Shopify orders join the one allocation: their reserved units are pulled before available stock, available stock is still
/// never exceeded, and Faire and Etsy orders draw only from available.
/// </summary>
public sealed class ShopifyOrderPlanningTests
{
    private static readonly Guid s_board = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_tray = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    private static readonly DateTimeOffset s_ordered = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Allocate_AvailableZeroWithOneReservedForTheShopifyOrder_PullsTheReservedUnit()
    {
        PlanOrder shopify = OrderSources.FromShopify(Shopify("#1001", null, null, Line(s_board, 1)));
        PlanOrder faire = Faire("FA-1", 5, s_board, 1);

        AllocatedPlan plan = OrderAllocator.Allocate([shopify, faire], Stock((s_board, 0)), Reserved((shopify.Key, s_board, 1)));

        LineAllocation shopifyLine = plan.Lines.Single(line => line.Order == shopify);
        LineAllocation faireLine = plan.Lines.Single(line => line.Order == faire);
        Assert.Equal((0, 1, 0), (shopifyLine.Pull, shopifyLine.Reserved, shopifyLine.Make));
        Assert.Equal((0, 0, 1), (faireLine.Pull, faireLine.Reserved, faireLine.Make));
    }

    [Fact]
    public void Allocate_CompetingOrders_NeverPullMoreThanAvailableAndUseReservedFirst()
    {
        PlanOrder early = OrderSources.FromShopify(Shopify("#1001", new DateOnly(2026, 12, 3), null, Line(s_board, 3)));
        PlanOrder faire = Faire("FA-1", 4, s_board, 2);
        PlanOrder etsy = Faire("ET-1", 5, s_board, 2) with { Channel = OrderChannel.Etsy, Key = "faire:etsy" };

        AllocatedPlan plan = OrderAllocator.Allocate([etsy, faire, early], Stock((s_board, 2)), Reserved((early.Key, s_board, 1)));

        Assert.Equal((2, 1, 0), Split(plan, early));
        Assert.Equal((0, 0, 2), Split(plan, faire));
        Assert.Equal((0, 0, 2), Split(plan, etsy));
        Assert.Equal(2, plan.Lines.Sum(line => line.Pull));
    }

    [Fact]
    public void Allocate_ReservedCreditedToALinkedFaireOrder_IsUsedByThatOrderOnly()
    {
        PlanOrder linked = Faire("FA-LINKED", 10, s_board, 1);
        PlanOrder other = Faire("FA-OTHER", 2, s_board, 1);

        AllocatedPlan plan = OrderAllocator.Allocate([linked, other], Stock((s_board, 0)), Reserved((linked.Key, s_board, 1)));

        Assert.Equal((0, 1, 0), Split(plan, linked));
        Assert.Equal((0, 0, 1), Split(plan, other));
    }

    [Fact]
    public void Allocate_UndatedShopifyOrders_PlanAfterDatedOrdersOldestFirst()
    {
        PlanOrder newer = OrderSources.FromShopify(Shopify("#1002", null, null, Line(s_board, 1)) with { OrderedAtUtc = s_ordered.AddDays(2) });
        PlanOrder older = OrderSources.FromShopify(Shopify("#1003", null, null, Line(s_board, 1)) with { OrderedAtUtc = s_ordered });
        PlanOrder dated = Faire("FA-1", 20, s_board, 1);

        AllocatedPlan plan = OrderAllocator.Allocate([newer, older, dated], Stock((s_board, 2)));

        Assert.Equal([dated, older, newer], plan.Lines.Select(line => line.Order));
        Assert.Equal((0, 0, 1), Split(plan, newer));
    }

    [Fact]
    public void FromShopify_PlansOnlyTheWorkshopsRemainingUnitsAndNeverUsesTheOrderDateAsTheDeadline()
    {
        ShopifyOrderResponse order = Shopify("#1001", null, null, Line(s_board, 2, elsewhere: 1), Line(s_tray, 0)) with { Location = "Mixed" };

        PlanOrder plan = OrderSources.FromShopify(order);

        Assert.Null(plan.ShipBy);
        Assert.True(plan.Shopify!.NeedsDeadline);
        Assert.Equal(1, plan.Shopify.RemainingElsewhere);
        Assert.Equal(2, Assert.Single(plan.Lines).Quantity);
        Assert.Equal(OrderChannel.Shopify, plan.Channel);
        Assert.Equal(OrderSources.ShopifyKey(order.Id), plan.Key);
    }

    [Fact]
    public void FromShopify_ShopifyDeadlineWinsOverThePlanningDate()
    {
        PlanOrder plan = OrderSources.FromShopify(Shopify("#1001", new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 20), Line(s_board, 1)));

        Assert.Equal(new DateOnly(2026, 12, 9), plan.ShipBy);
        Assert.False(plan.Shopify!.NeedsDeadline);
    }

    [Fact]
    public void Reservations_MapsShopifyAndFaireCreditsToPlanKeys()
    {
        Guid shopifyId = Guid.NewGuid();
        Guid faireId = Guid.NewGuid();
        var snapshot = new ShopifyOrdersResponse(true, null, null, null, null, null, [],
            [new ShopifyReservationResponse("Shopify", shopifyId, s_board, 1), new ShopifyReservationResponse("Faire", faireId, s_board, 2), new ShopifyReservationResponse("Other", faireId, s_board, 5)],
            []);

        IReadOnlyDictionary<(string OrderKey, Guid VariantId), int> units = OrderSources.Reservations(snapshot);

        Assert.Equal(2, units.Count);
        Assert.Equal(1, units[(OrderSources.ShopifyKey(shopifyId), s_board)]);
        Assert.Equal(2, units[(OrderSources.FaireKey(faireId), s_board)]);
    }

    [Fact]
    public void Build_SummaryAndGroupsCountReservedApartFromPull()
    {
        PlanOrder shopify = OrderSources.FromShopify(Shopify("#1001", new DateOnly(2026, 12, 3), null, Line(s_board, 2)));
        AllocatedPlan plan = OrderAllocator.Allocate([shopify], Stock((s_board, 1)), Reserved((shopify.Key, s_board, 1)));

        PlanViewModel view = PlanViewBuilder.Build(plan, null, PlanFilter.None);

        Assert.Equal((1, 1, 0), (view.Summary.Pull, view.Summary.Reserved, view.Summary.Make));
        Assert.Equal((1, 1), (view.Groups[0].Pull, view.Groups[0].Reserved));
    }

    [Fact]
    public void ReviewItems_ListPaymentHoldLocationUnmatchedAndProduction()
    {
        ShopifyOrderResponse order = Shopify("#1001", null, null, Line(null, 1)) with
        {
            IsPaymentPending = true,
            FinancialStatus = "PENDING",
            HoldReason = "AWAITING_PAYMENT",
            Location = "Unverified",
            ProductionNotes = ["Bread board: Shopify now needs 1, but 2 units are in production for it."],
        };

        IReadOnlyList<string> items = ShopifyText.ReviewItems(order);

        Assert.Contains("Payment is pending in Shopify.", items);
        Assert.Contains("On hold in Shopify: awaiting payment.", items);
        Assert.Contains(items, item => item.Contains("could not be checked", StringComparison.Ordinal));
        Assert.Contains(items, item => item.Contains("not matched", StringComparison.Ordinal));
        Assert.Contains(items, item => item.Contains("in production", StringComparison.Ordinal));
    }

    private static (int Pull, int Reserved, int Make) Split(AllocatedPlan plan, PlanOrder order)
    {
        LineAllocation[] lines = [.. plan.Lines.Where(line => line.Order == order)];
        return (lines.Sum(line => line.Pull), lines.Sum(line => line.Reserved), lines.Sum(line => line.Make));
    }

    private static PlanOrder Faire(string number, int day, Guid variant, int quantity) =>
        new("faire:" + number, Guid.NewGuid(), OrderChannel.Faire, number, new DateOnly(2026, 12, day), null, false,
            [new PlanLine(0, Guid.NewGuid(), variant, "Board", null, "SKU", "SKU", "Board", quantity)]);

    private static Dictionary<Guid, StockLookup> Stock(params (Guid Variant, int Available)[] entries) =>
        entries.ToDictionary(entry => entry.Variant, entry => new StockLookup(entry.Available, null, null));

    private static Dictionary<(string OrderKey, Guid VariantId), int> Reserved(params (string Key, Guid Variant, int Units)[] entries) =>
        entries.ToDictionary(entry => (entry.Key, entry.Variant), entry => entry.Units);

    private static ShopifyOrderLineResponse Line(Guid? variant, int atWorkshop, int elsewhere = 0) =>
        new(Guid.NewGuid(), "Bread board", "Cherry", "BB-CH-01", variant, false, variant is null ? null : "Bread board – Cherry", variant is null ? null : "BB-CH-01",
            atWorkshop + elsewhere, atWorkshop, elsewhere, "\"AAAAAAAAB9E=\"");

    private static ShopifyOrderResponse Shopify(string name, DateOnly? shopifyShipBy, DateOnly? planningShipBy, params ShopifyOrderLineResponse[] lines) =>
        new(Guid.NewGuid(), "gid://shopify/Order/" + name.TrimStart('#'), name, s_ordered, shopifyShipBy, planningShipBy, "PAID", "UNFULFILLED", "Workshop", null,
            false, null, null, false, null, "None", "Open", true, "\"AAAAAAAAB9E=\"", lines, []);
}
