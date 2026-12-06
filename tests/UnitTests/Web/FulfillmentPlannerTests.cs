using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Web.Fulfillment;

namespace PenguinPlank.UnitTests.Web;

public sealed class FulfillmentPlannerTests
{
    private static readonly Guid s_a = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid s_b = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly DateTimeOffset s_synced = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);

    private static DemandLine Line(Guid? variant, int quantity, string order = "FA-1", int day = 10, bool inShopify = false) =>
        new(order, new DateOnly(2026, 12, day), 0, variant, variant is null ? null : "Item " + variant.Value.ToString("N")[^1], "SKU", "Board", quantity, inShopify);

    private static StockLookup Known(int available) => new(available, null, s_synced);

    private static StockLookup Unknown(string reason) => new(null, reason, null);

    private static Dictionary<Guid, StockLookup> Stock(params (Guid Variant, StockLookup Lookup)[] entries) =>
        entries.ToDictionary(entry => entry.Variant, entry => entry.Lookup);

    [Fact]
    public void Build_TwoLinesOfOneVariantInOneOrder_KeepsTwoDistinctRowsWithTheirOwnSkus()
    {
        DemandLine first = new("FA-1", new DateOnly(2026, 12, 10), 1, s_a, "Item a", "BB-CH-01", "Cherry board", 2);
        DemandLine second = new("FA-1", new DateOnly(2026, 12, 10), 2, s_a, "Item a", "BB-WAL-01", "Walnut board", 2);

        FulfillmentPlan plan = FulfillmentPlanner.Build([first, second], Stock((s_a, Known(1))));

        Assert.Equal(2, plan.Rows.Count);
        Assert.Equal([1, 2], plan.Rows.Select(row => row.Position).Order());
        Assert.Equal(["BB-CH-01", "BB-WAL-01"], plan.Rows.Select(row => row.Sku).Order(StringComparer.Ordinal));
        Assert.NotEqual(plan.Rows[0], plan.Rows[1]);
        Assert.Equal(1, plan.Rows.Sum(row => row.Pull));
        Assert.Equal(3, plan.Rows.Sum(row => row.Make));
    }

    [Theory]
    [InlineData(3, 1, 1, 2)]
    [InlineData(3, 3, 3, 0)]
    [InlineData(3, 10, 3, 0)]
    [InlineData(3, 0, 0, 3)]
    [InlineData(3, -2, 0, 3)]
    public void Build_VerifiedStock_PullsTheLesserOfOrderedAndAvailableAndMakesTheRest(int ordered, int available, int pull, int make)
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, ordered)], Stock((s_a, Known(available))));

        PlanRow row = Assert.Single(plan.Rows);
        Assert.Equal(available, row.Available);
        Assert.Equal(pull, row.Pull);
        Assert.Equal(make, row.Make);
        Assert.Equal(StockState.Verified, row.State);
        Assert.True(plan.IsComplete);
    }

    [Fact]
    public void Build_SharedSku_AllocatesStockToTheEarliestShipDateFirst()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build(
            [Line(s_a, 2, "FA-LATE", day: 20), Line(s_a, 2, "FA-EARLY", day: 9)],
            Stock((s_a, Known(3))));

        PlanRow early = plan.Rows.Single(row => row.OrderLabel == "FA-EARLY");
        PlanRow late = plan.Rows.Single(row => row.OrderLabel == "FA-LATE");
        Assert.Equal((2, 0), (early.Pull!.Value, early.Make!.Value));
        Assert.Equal((1, 1), (late.Pull!.Value, late.Make!.Value));
        Assert.Equal(3, plan.PullUnits);
        Assert.Equal(1, plan.MakeUnits);
    }

    [Fact]
    public void Build_SharedSkuSameShipDate_TieBreaksByOrderNumberSoTheResultIsStable()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build(
            [Line(s_a, 2, "FA-2"), Line(s_a, 2, "FA-1")],
            Stock((s_a, Known(2))));

        Assert.Equal(2, plan.Rows.Single(row => row.OrderLabel == "FA-1").Pull);
        Assert.Equal(0, plan.Rows.Single(row => row.OrderLabel == "FA-2").Pull);
    }

    [Fact]
    public void Build_ManualItem_IsServedAfterDatedOrders()
    {
        DemandLine manual = new("Manual", null, 0, s_a, "Item a", null, "Item a", 2);

        FulfillmentPlan plan = FulfillmentPlanner.Build([manual, Line(s_a, 2, "FA-1")], Stock((s_a, Known(2))));

        Assert.Equal(2, plan.Rows.Single(row => row.OrderLabel == "FA-1").Pull);
        Assert.Equal(2, plan.Rows.Single(row => row.OrderLabel == "Manual").Make);
    }

    [Fact]
    public void Build_VerifiedZero_MakesTheFullQuantity()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 4)], Stock((s_a, Known(0))));

        Assert.Equal((StockState.Verified, 0, 4), (plan.Rows[0].State, plan.Rows[0].Pull!.Value, plan.Rows[0].Make!.Value));
    }

    [Fact]
    public void Build_UnknownStock_LeavesTheSplitUnresolvedAndKeepsTheReason()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 2)], Stock((s_a, Unknown("VariantNotLinked"))));

        PlanRow row = Assert.Single(plan.Rows);
        Assert.Equal(StockState.Unknown, row.State);
        Assert.Null(row.Pull);
        Assert.Null(row.Make);
        Assert.Equal("VariantNotLinked", row.UnknownReason);
        Assert.Equal(2, plan.StockUnresolvedUnits);
    }

    [Fact]
    public void Build_VariantMissingFromTheStockResponse_IsUnknownBecauseTheReadFailed()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 2)], Stock());

        Assert.Equal("ReadFailed", Assert.Single(plan.Rows).UnknownReason);
    }

    [Fact]
    public void Build_OrderAlreadyInShopify_NeedsReconcileAndTakesNoStock()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build(
            [Line(s_a, 2, "FA-SHOPIFY", day: 5, inShopify: true), Line(s_a, 3, "FA-OTHER", day: 9)],
            Stock((s_a, Known(3))));

        PlanRow flagged = plan.Rows.Single(row => row.OrderLabel == "FA-SHOPIFY");
        Assert.Equal(StockState.NeedsReconcile, flagged.State);
        Assert.Null(flagged.Make);
        Assert.Equal(3, plan.Rows.Single(row => row.OrderLabel == "FA-OTHER").Pull);
        Assert.Equal(2, plan.StockUnresolvedUnits);
        Assert.False(plan.IsComplete);
    }

    [Fact]
    public void Build_UnmatchedLine_IsCountedSeparatelyAndMakesThePlanIncomplete()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 2), Line(null, 3)], Stock((s_a, Known(5))));

        Assert.Equal(5, plan.OrderedUnits);
        Assert.Equal(2, plan.PullUnits);
        Assert.Equal(3, plan.UnresolvedUnits);
        Assert.Equal(0, plan.StockUnresolvedUnits);
        Assert.Single(plan.Unmatched);
    }

    [Fact]
    public void Build_SortsShortagesFirst()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 1), Line(s_b, 4)], Stock((s_a, Known(9)), (s_b, Known(0))));

        Assert.Equal(s_b, plan.Rows[0].VariantId);
    }

    [Fact]
    public void Filter_PartlyCoveredRow_AppearsInBothViews()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 3), Line(s_b, 1)], Stock((s_a, Known(1)), (s_b, Known(4))));

        Assert.Equal([s_a], plan.Filter(PlanFilter.ToMake).Select(row => row.VariantId));
        Assert.Equal(2, plan.Filter(PlanFilter.ReadyToPull).Count);
    }

    [Fact]
    public void Build_QuantityOverflow_Throws() =>
        Assert.Throws<OverflowException>(() => FulfillmentPlanner.Build([Line(s_a, int.MaxValue), Line(s_a, 1)], Stock((s_a, Known(0)))));

    [Fact]
    public void Build_RandomDemandAndStock_CountsEachUnitOfStockOnceAndAccountsForEveryOrderedUnit()
    {
        var random = new Random(20261205);
        Guid[] variants = [s_a, s_b, Guid.NewGuid()];
        for (int round = 0; round < 500; round++)
        {
            List<DemandLine> demand = [.. Enumerable.Range(0, random.Next(0, 9)).Select(index => Line(
                random.Next(6) == 0 ? null : variants[random.Next(variants.Length)],
                random.Next(0, 6),
                $"FA-{index}",
                random.Next(1, 28),
                random.Next(6) == 0))];
            Dictionary<Guid, StockLookup> stock = variants.ToDictionary(
                id => id,
                id => random.Next(4) == 0 ? Unknown("NoInventoryRecord") : Known(random.Next(-1, 8)));

            FulfillmentPlan plan = FulfillmentPlanner.Build(demand, stock);

            Assert.Equal(plan.OrderedUnits, plan.PullUnits + plan.MakeUnits + plan.UnresolvedUnits);
            foreach (IGrouping<Guid, PlanRow> group in plan.Rows.Where(row => row.State == StockState.Verified).GroupBy(row => row.VariantId))
            {
                Assert.True(group.Sum(row => row.Pull!.Value) <= Math.Max(0, stock[group.Key].Available!.Value));
            }
        }
    }
}

public sealed class LumberScopeTests
{
    private static readonly Guid s_a = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid s_b = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    private static FulfillmentPlan PlanOf(params (Guid Variant, int Ordered, int? Available)[] rows) =>
        FulfillmentPlanner.Build(
            [.. rows.Select((row, index) => new DemandLine($"FA-{index}", new DateOnly(2026, 12, 10), 0, row.Variant, "Item", "SKU", "Board", row.Ordered))],
            rows.ToDictionary(row => row.Variant, row => new StockLookup(row.Available, row.Available is null ? "NoInventoryRecord" : null, null)));

    [Fact]
    public void From_PartlyCoveredVariantWithRecipe_EstimatesOnlyTheMakeQuantity()
    {
        LumberScope scope = LumberScope.From(PlanOf((s_a, 3, 1)), new HashSet<Guid> { s_a });

        Assert.Equal(2, Assert.Single(scope.Estimable).Quantity);
        Assert.False(scope.IsIncomplete);
        Assert.False(scope.IsPartial);
    }

    [Fact]
    public void From_SameVariantOnTwoOrders_SumsTheMakeQuantities()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build(
            [new DemandLine("FA-1", new DateOnly(2026, 12, 1), 0, s_a, "Item", "SKU", "Board", 2), new DemandLine("FA-2", new DateOnly(2026, 12, 2), 0, s_a, "Item", "SKU", "Board", 2)],
            new Dictionary<Guid, StockLookup> { [s_a] = new(1, null, null) });

        Assert.Equal(3, Assert.Single(LumberScope.From(plan, new HashSet<Guid> { s_a }).Estimable).Quantity);
    }

    [Fact]
    public void From_ShortageWithoutRecipe_StaysVisibleAndMarksTheScopeIncomplete()
    {
        LumberScope scope = LumberScope.From(PlanOf((s_a, 3, 1), (s_b, 2, 0)), new HashSet<Guid> { s_a });

        Assert.Equal(s_b, Assert.Single(scope.MissingRecipe).VariantId);
        Assert.True(scope.IsIncomplete);
    }

    [Fact]
    public void From_KnownMakeAlongsideUnknownStock_IsPartial()
    {
        LumberScope scope = LumberScope.From(PlanOf((s_a, 3, 1), (s_b, 2, null)), new HashSet<Guid> { s_a, s_b });

        Assert.True(scope.IsPartial);
        Assert.True(scope.StockUnresolved);
        Assert.Equal(2, Assert.Single(scope.Estimable).Quantity);
    }

    [Fact]
    public void From_OnlyUnknownStock_HasNoMakeButIsPendingAStockCheck()
    {
        LumberScope scope = LumberScope.From(PlanOf((s_a, 2, null)), new HashSet<Guid> { s_a });

        Assert.False(scope.HasMake);
        Assert.False(scope.IsPartial);
        Assert.True(scope.StockUnresolved);
    }

    [Fact]
    public void From_FullyCovered_NeedsNoLumberAndNothingIsPending()
    {
        LumberScope scope = LumberScope.From(PlanOf((s_a, 2, 5)), new HashSet<Guid> { s_a });

        Assert.False(scope.HasMake);
        Assert.False(scope.StockUnresolved);
    }
}

public sealed class PlanTextTests
{
    private static FaireOrderResponse Order(string number, DateOnly ship, params int?[] quantitiesWithMatch) =>
        new(Guid.NewGuid(), number, new DateOnly(2026, 12, 1), ship,
            [.. quantitiesWithMatch.Select(q => new FaireOrderLineResponse(Guid.NewGuid(), null, "Board", q ?? 1, 1, q is null ? null : Guid.NewGuid(), null, "\"v\""))]);

    [Fact]
    public void Headline_NothingSelected_IsEmpty() => Assert.Equal(string.Empty, PlanText.Headline([]));

    [Fact]
    public void Headline_OneOrder_NamesTheOrderAndShipDate() =>
        Assert.StartsWith("Order FA-9", PlanText.Headline([Order("FA-9", new DateOnly(2026, 12, 20))]), StringComparison.Ordinal);

    [Fact]
    public void Headline_Batch_ShowsCountAndEarliestShipDate()
    {
        string text = PlanText.Headline([Order("A", new DateOnly(2026, 12, 20)), Order("B", new DateOnly(2026, 12, 5))]);

        Assert.StartsWith("2 orders", text, StringComparison.Ordinal);
        Assert.Contains(new DateOnly(2026, 12, 5).ToString("d", System.Globalization.CultureInfo.CurrentCulture), text, StringComparison.Ordinal);
    }

    [Fact]
    public void UnitsAndUnmatchedLines_CountLines()
    {
        FaireOrderResponse order = Order("A", new DateOnly(2026, 12, 20), 2, null, 3);

        Assert.Equal(6, PlanText.Units(order));
        Assert.Equal(1, PlanText.UnmatchedLines(order));
    }

    [Fact]
    public void SyncTime_Missing_SaysNever() => Assert.Equal("never", PlanText.SyncTime(null));

    [Theory]
    [InlineData("VariantNotLinked", "not linked to a Shopify variant")]
    [InlineData("NoInventoryRecord", "no inventory record")]
    [InlineData("WorkshopNotLinkedToShopify", "Refresh from Shopify")]
    [InlineData("NoInventorySynced", "synced")]
    [InlineData("SerializedTracking", "tracked by piece")]
    [InlineData("ReadFailed", "could not be read")]
    public void UnknownReason_EachCode_NamesTheSpecificReason(string code, string expected) =>
        Assert.Contains(expected, PlanText.UnknownReason(code), StringComparison.Ordinal);
}
