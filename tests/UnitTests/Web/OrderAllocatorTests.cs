using PenguinPlank.Web.Fulfillment;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Finished stock is allocated once across every open order by ship date; a single order shows its share of that one plan;
/// a linked Shopify order counts once and, like every order, pulls only from Shopify's available count.
/// </summary>
public sealed class OrderAllocatorTests
{
    private static readonly Guid s_board = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_tray = Guid.Parse("00000000-0000-0000-0000-0000000000b2");

    private static PlanLine Line(Guid? variant, int quantity, int position = 0, string? sourceSku = "SKU", string? matchedSku = "SKU", bool verified = false) =>
        new(position, Guid.NewGuid(), variant, "Board", null, matchedSku, sourceSku, "Board", quantity, verified);

    private static PlanOrder Order(string number, int day, params PlanLine[] lines) =>
        new("faire:" + number, Guid.NewGuid(), OrderChannel.Faire, number, new DateOnly(2026, 12, day), null, false, lines);

    private static Dictionary<Guid, StockLookup> Stock(params (Guid Variant, int? Available)[] entries) =>
        entries.ToDictionary(entry => entry.Variant, entry => new StockLookup(entry.Available, entry.Available is null ? "NoInventoryRecord" : null, null));

    [Fact]
    public void Allocate_TwoOrdersOfThreeWithFourAvailable_GivesTheEarlierOrderThreeAndTheLaterOneAndTwoToMake()
    {
        PlanOrder later = Order("LATE", 20, Line(s_board, 3));
        PlanOrder earlier = Order("EARLY", 10, Line(s_board, 3));

        AllocatedPlan plan = OrderAllocator.Allocate([later, earlier], Stock((s_board, 4)));

        LineAllocation early = plan.Lines.Single(line => line.Order == earlier);
        LineAllocation late = plan.Lines.Single(line => line.Order == later);
        Assert.Equal((3, 0), (early.Pull, early.Make));
        Assert.Equal((1, 2), (late.Pull, late.Make));
    }

    [Fact]
    public void Build_SingleLaterOrder_ShowsItsShareOfTheFullPlanNotTheWholePool()
    {
        PlanOrder later = Order("LATE", 20, Line(s_board, 3));
        PlanOrder earlier = Order("EARLY", 10, Line(s_board, 3));
        AllocatedPlan plan = OrderAllocator.Allocate([earlier, later], Stock((s_board, 4)));

        PlanViewModel alone = PlanViewBuilder.Build(plan, later.Key, PlanFilter.None);
        PlanViewModel all = PlanViewBuilder.Build(plan, null, PlanFilter.None);

        Assert.Equal((1, 2), (alone.Summary.Pull, alone.Summary.Make));
        Assert.Equal((4, 2), (all.Summary.Pull, all.Summary.Make));
        PlanVariantGroup combined = Assert.Single(all.Groups);
        Assert.Equal((6, 4, 2), (combined.Ordered, combined.Pull, combined.Make));
        Assert.Equal(2, combined.Lines.Count);
    }

    [Fact]
    public void Allocate_SameShipDate_BreaksTheTieByOrderNumberThenLinePosition()
    {
        PlanOrder b = Order("B-2", 10, Line(s_board, 2, position: 0));
        PlanOrder a = Order("A-1", 10, Line(s_board, 2, position: 1), Line(s_board, 2, position: 0));

        AllocatedPlan plan = OrderAllocator.Allocate([b, a], Stock((s_board, 3)));

        Assert.Equal(
            [("A-1", 0, 2), ("A-1", 1, 1), ("B-2", 0, 0)],
            plan.Lines.Select(line => (line.Order.Number, line.Line.Position, line.Pull)));
    }

    [Fact]
    public void Allocate_DisplayFilter_DoesNotChangeTheAllocation()
    {
        PlanOrder earlier = Order("EARLY", 10, Line(s_board, 3));
        PlanOrder later = Order("LATE", 20, Line(s_board, 3));
        AllocatedPlan plan = OrderAllocator.Allocate([earlier, later], Stock((s_board, 4)));

        PlanViewModel filtered = PlanViewBuilder.Build(plan, null, new PlanFilter(new HashSet<OrderChannel>(), new DateOnly(2026, 12, 15)));

        Assert.Equal("EARLY", Assert.Single(filtered.Orders).Number);
        Assert.Equal((3, 0), (filtered.Summary.Pull, filtered.Summary.Make));
        PlanViewModel lateOnly = PlanViewBuilder.Build(plan, later.Key, PlanFilter.None);
        Assert.Equal((1, 2), (lateOnly.Summary.Pull, lateOnly.Summary.Make));
    }

    [Fact]
    public void Allocate_UnknownStock_LeavesTheLineUnresolvedAndMakesNothing()
    {
        PlanOrder order = Order("A", 10, Line(s_board, 2), Line(s_tray, 1, position: 1));

        AllocatedPlan plan = OrderAllocator.Allocate([order], Stock((s_board, null), (s_tray, 5)));

        LineAllocation board = plan.Lines.Single(line => line.Line.VariantId == s_board);
        Assert.Equal(AllocationState.StockUnknown, board.State);
        Assert.Equal((0, 0, 2), (board.Pull, board.Make, board.Unresolved));
        PlanViewModel view = PlanViewBuilder.Build(plan, null, PlanFilter.None);
        Assert.Equal((1, 0, 2), (view.Summary.Pull, view.Summary.Make, view.Summary.StockUnknown));
    }

    [Fact]
    public void Allocate_NegativeAvailable_IsTreatedAsNoStock()
    {
        AllocatedPlan plan = OrderAllocator.Allocate([Order("A", 10, Line(s_board, 2))], Stock((s_board, -3)));

        Assert.Equal((0, 2), (plan.Lines[0].Pull, plan.Lines[0].Make));
    }

    [Fact]
    public void Allocate_UnmatchedLine_IsUnresolvedAndListedForMatching()
    {
        PlanOrder order = Order("A", 10, Line(null, 4, sourceSku: "X-1", matchedSku: null));

        PlanViewModel view = PlanViewBuilder.Build(OrderAllocator.Allocate([order], Stock()), null, PlanFilter.None);

        Assert.Equal(4, view.Summary.Unmatched);
        Assert.Single(view.Unmatched);
        Assert.Empty(view.Groups);
    }

    // Regression: the bread boards (BB-CH-01, BB-WAL-01) showed Pull 1 with Shopify available 0 because a linked Shopify
    // order's units were counted on top of the available count. Pull now comes only from Shopify available.
    [Fact]
    public void Allocate_LinkedOrderAvailableZero_PullsNoneAndMakesOne()
    {
        PlanOrder linked = Order("HEY5K394NB", 10, Line(s_board, 1), Line(s_tray, 1, position: 1)) with { ShopifyOrderReference = "#HEY5K394NB" };

        AllocatedPlan plan = OrderAllocator.Allocate([linked], Stock((s_board, 0), (s_tray, 0)));

        Assert.All(plan.Lines, line => Assert.Equal((AllocationState.Allocated, 0, 1), (line.State, line.Pull, line.Make)));
    }

    [Fact]
    public void Allocate_OrderedOneAvailableZero_PullsNoneAndMakesOne()
    {
        LineAllocation line = Assert.Single(OrderAllocator.Allocate([Order("A", 10, Line(s_board, 1))], Stock((s_board, 0))).Lines);

        Assert.Equal((AllocationState.Allocated, 0, 1), (line.State, line.Pull, line.Make));
    }

    [Fact]
    public void Allocate_OrderedOneAvailableTwo_PullsOne()
    {
        LineAllocation line = Assert.Single(OrderAllocator.Allocate([Order("A", 10, Line(s_board, 1))], Stock((s_board, 2))).Lines);

        Assert.Equal((1, 0), (line.Pull, line.Make));
    }

    [Fact]
    public void Allocate_LinkedOrder_DrawsFromAvailableLikeAnyOrderAndCountsOnce()
    {
        PlanOrder linked = Order("LINKED", 10, Line(s_board, 3)) with { ShopifyOrderReference = "#1042" };
        PlanOrder other = Order("OTHER", 12, Line(s_board, 2));

        AllocatedPlan plan = OrderAllocator.Allocate([other, linked], Stock((s_board, 4)));

        LineAllocation first = plan.Lines.Single(line => line.Order == linked);
        Assert.Equal((3, 0), (first.Pull, first.Make));
        LineAllocation second = plan.Lines.Single(line => line.Order == other);
        Assert.Equal((1, 1), (second.Pull, second.Make));
        Assert.Equal(5, PlanViewBuilder.Build(plan, null, PlanFilter.None).Summary.Ordered);
    }

    [Fact]
    public void Allocate_TwoOrdersCompetingForOneUnit_AllocateItOnceToTheEarlierOrder()
    {
        PlanOrder later = Order("LATER", 12, Line(s_board, 1));
        PlanOrder earlier = Order("EARLIER", 10, Line(s_board, 1));

        AllocatedPlan plan = OrderAllocator.Allocate([later, earlier], Stock((s_board, 1)));

        Assert.Equal(1, plan.Lines.Sum(line => line.Pull));
        Assert.Equal(1, plan.Lines.Single(line => line.Order == earlier).Pull);
        Assert.Equal(1, plan.Lines.Single(line => line.Order == later).Make);
    }

    [Fact]
    public void Allocate_AvailableDropsFromOneToZero_TheEarlierPullIsGone()
    {
        PlanOrder order = Order("A", 10, Line(s_board, 1));

        LineAllocation before = Assert.Single(OrderAllocator.Allocate([order], Stock((s_board, 1))).Lines);
        LineAllocation after = Assert.Single(OrderAllocator.Allocate([order], Stock((s_board, 0))).Lines);

        Assert.Equal((1, 0), (before.Pull, before.Make));
        Assert.Equal((0, 1), (after.Pull, after.Make));
    }

    [Fact]
    public void Allocate_PullNeverExceedsAvailableForAVariant()
    {
        PlanOrder[] orders = [.. Enumerable.Range(1, 6).Select(day => Order($"O{day}", day, Line(s_board, 2)) with { ShopifyOrderReference = day % 2 == 0 ? $"#{day}" : null })];

        AllocatedPlan plan = OrderAllocator.Allocate(orders, Stock((s_board, 3)));

        Assert.Equal(3, plan.Lines.Sum(line => line.Pull));
        Assert.All(plan.Lines, line => Assert.InRange(line.Pull, 0, line.Line.Quantity));
    }

    [Fact]
    public void Allocate_InventoryReadFailed_PullsNothingAndStaysUnknown()
    {
        LineAllocation line = Assert.Single(OrderAllocator.Allocate([Order("A", 10, Line(s_board, 1))], new Dictionary<Guid, StockLookup>()).Lines);

        Assert.Equal((AllocationState.StockUnknown, 0, 0), (line.State, line.Pull, line.Make));
    }

    [Fact]
    public void Allocate_OldInShopifyTickWithoutLink_FlagsTheOrderForALink()
    {
        PlanOrder ticked = Order("TICKED", 10, Line(s_board, 2)) with { NeedsShopifyLink = true };

        PlanViewModel view = PlanViewBuilder.Build(OrderAllocator.Allocate([ticked], Stock((s_board, 5))), null, PlanFilter.None);

        Assert.Equal(2, view.Summary.NeedsShopifyLink);
        Assert.Equal(0, view.Summary.Pull);
    }

    [Fact]
    public void Build_MakeOfAnUncheckedSkuMismatch_IsLeftOutOfTheLumberItems()
    {
        PlanOrder order = Order("A", 10,
            Line(s_board, 2, 0, sourceSku: "BB-WAL-01", matchedSku: "BB-CH-01"),
            Line(s_tray, 1, 1));

        PlanViewModel view = PlanViewBuilder.Build(OrderAllocator.Allocate([order], Stock((s_board, 0), (s_tray, 0))), null, PlanFilter.None);

        Assert.Equal(2, view.Summary.MatchCheck);
        Assert.Equal(3, view.Summary.Make);
        MakeItem item = Assert.Single(view.LumberItems);
        Assert.Equal((s_tray, 1), (item.VariantId, item.Quantity));
    }

    [Fact]
    public void Build_ConfirmedSkuMismatch_CountsItsLumber()
    {
        PlanOrder order = Order("A", 10, Line(s_board, 2, sourceSku: "BB-WAL-01", matchedSku: "BB-CH-01", verified: true));

        PlanViewModel view = PlanViewBuilder.Build(OrderAllocator.Allocate([order], Stock((s_board, 0))), null, PlanFilter.None);

        Assert.Equal(0, view.Summary.MatchCheck);
        Assert.Equal(2, Assert.Single(view.LumberItems).Quantity);
        Assert.True(Assert.Single(view.Groups).HasSkuDifference);
    }

    [Fact]
    public void Build_ThreeOrders_SumsLumberItemsPerVariantForOneSharedList()
    {
        PlanOrder[] orders = [Order("A", 10, Line(s_board, 1)), Order("B", 11, Line(s_board, 2)), Order("C", 12, Line(s_board, 3), Line(s_tray, 1, 1))];

        PlanViewModel view = PlanViewBuilder.Build(OrderAllocator.Allocate(orders, Stock((s_board, 0), (s_tray, 0))), null, PlanFilter.None);

        Assert.Equal(3, view.Orders.Count);
        Assert.Equal([(s_board, 6), (s_tray, 1)], view.LumberItems.Select(item => (item.VariantId, item.Quantity)).OrderBy(item => item.Item1));
    }

    [Fact]
    public void Filter_Channel_ShowsOnlyThatChannelAndManualItemsKeepTheirOwnChannel()
    {
        PlanOrder faire = Order("A", 10, Line(s_board, 1));
        PlanOrder manual = OrderSources.FromManual([new ManualPlanItem(s_tray, "Tray")])!;
        AllocatedPlan plan = OrderAllocator.Allocate([faire, manual], Stock((s_board, 0), (s_tray, 0)));

        PlanViewModel view = PlanViewBuilder.Build(plan, null, new PlanFilter(new HashSet<OrderChannel> { OrderChannel.Manual }, null));

        Assert.Equal(OrderChannel.Manual, Assert.Single(view.Orders).Channel);
    }
}
