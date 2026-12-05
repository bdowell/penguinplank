using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Web.Fulfillment;

namespace PenguinPlank.UnitTests.Web;

public sealed class FulfillmentPlannerTests
{
    private static readonly Guid s_a = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid s_b = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    private static DemandLine Line(Guid? variant, int quantity, string order = "FA-1") =>
        new(order, variant, variant is null ? null : "Item " + variant.Value.ToString("N")[^1], "SKU", "Board", quantity);

    private static Dictionary<Guid, int?> Stock(params (Guid Variant, int? Available)[] entries) =>
        entries.ToDictionary(entry => entry.Variant, entry => entry.Available);

    [Theory]
    [InlineData(3, 1, 1, 2)]
    [InlineData(3, 3, 3, 0)]
    [InlineData(3, 10, 3, 0)]
    [InlineData(3, 0, 0, 3)]
    [InlineData(3, -2, 0, 3)]
    public void Build_VerifiedStock_PullsMinOfOrderedAndAvailableAndMakesTheRest(int ordered, int available, int pull, int make)
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, ordered)], Stock((s_a, available)));

        PlanRow row = Assert.Single(plan.Rows);
        Assert.Equal(pull, row.Pull);
        Assert.Equal(make, row.Make);
        Assert.Equal(StockState.Verified, row.State);
        Assert.True(plan.IsComplete);
    }

    [Fact]
    public void Build_SameVariantOnTwoOrders_SumsDemandBeforeComparing()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 2, "FA-1"), Line(s_a, 2, "FA-2")], Stock((s_a, 3)));

        PlanRow row = Assert.Single(plan.Rows);
        Assert.Equal(4, row.Ordered);
        Assert.Equal(3, row.Pull);
        Assert.Equal(1, row.Make);
    }

    [Fact]
    public void Build_UnknownOrMissingStock_LeavesTheSplitUnresolved()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 2), Line(s_b, 5)], Stock((s_a, null)));

        Assert.All(plan.Rows, row =>
        {
            Assert.Equal(StockState.Unknown, row.State);
            Assert.Null(row.Pull);
            Assert.Null(row.Make);
        });
        Assert.Equal(7, plan.UnresolvedUnits);
        Assert.Equal(0, plan.PullUnits + plan.MakeUnits);
        Assert.False(plan.IsComplete);
    }

    [Fact]
    public void Build_VerifiedZero_IsDifferentFromUnknown()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 2)], Stock((s_a, 0)));

        Assert.Equal(StockState.Verified, plan.Rows[0].State);
        Assert.Equal(2, plan.Rows[0].Make);
    }

    [Fact]
    public void Build_UnmatchedLine_IsCountedSeparatelyAndMakesThePlanIncomplete()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 2), Line(null, 3)], Stock((s_a, 5)));

        Assert.Equal(5, plan.OrderedUnits);
        Assert.Equal(2, plan.PullUnits);
        Assert.Equal(3, plan.UnresolvedUnits);
        Assert.Single(plan.Unmatched);
        Assert.False(plan.IsComplete);
    }

    [Fact]
    public void Build_SortsShortagesFirstThenUnknownThenCovered()
    {
        Guid c = Guid.Parse("00000000-0000-0000-0000-00000000000c");
        FulfillmentPlan plan = FulfillmentPlanner.Build(
            [Line(s_a, 1), Line(s_b, 4), Line(c, 2)],
            Stock((s_a, 9), (s_b, 0), (c, null)));

        Assert.Equal([s_b, c, s_a], plan.Rows.Select(row => row.VariantId));
    }

    [Fact]
    public void Filter_PartlyCoveredRow_AppearsInBothViewsAndFullyCoveredOnlyInPull()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 3), Line(s_b, 1)], Stock((s_a, 1), (s_b, 4)));

        Assert.Equal([s_a], plan.Filter(PlanFilter.ToMake).Select(row => row.VariantId));
        Assert.Equal(2, plan.Filter(PlanFilter.ReadyToPull).Count);
        Assert.Equal(2, plan.Filter(PlanFilter.All).Count);
    }

    [Fact]
    public void Build_ZeroQuantityLines_AreIgnored()
    {
        FulfillmentPlan plan = FulfillmentPlanner.Build([Line(s_a, 0), Line(null, 0)], Stock());

        Assert.Empty(plan.Rows);
        Assert.Empty(plan.Unmatched);
        Assert.True(plan.IsComplete);
    }

    [Fact]
    public void Build_QuantityOverflow_Throws() =>
        Assert.Throws<OverflowException>(() => FulfillmentPlanner.Build([Line(s_a, int.MaxValue), Line(s_a, 1)], Stock((s_a, 0))));

    [Fact]
    public void Build_RandomDemandAndStock_AlwaysAccountsForEveryOrderedUnit()
    {
        var random = new Random(20261205);
        Guid[] variants = [s_a, s_b, Guid.NewGuid(), Guid.NewGuid()];
        for (int round = 0; round < 500; round++)
        {
            List<DemandLine> demand = [.. Enumerable.Range(0, random.Next(0, 8))
                .Select(_ => Line(random.Next(5) == 0 ? null : variants[random.Next(variants.Length)], random.Next(0, 6)))];
            Dictionary<Guid, int?> stock = variants.ToDictionary(id => id, id => random.Next(3) == 0 ? (int?)null : random.Next(-1, 8));

            FulfillmentPlan plan = FulfillmentPlanner.Build(demand, stock);

            Assert.Equal(plan.OrderedUnits, plan.PullUnits + plan.MakeUnits + plan.UnresolvedUnits);
            Assert.All(plan.Rows.Where(row => row.State == StockState.Verified), row => Assert.Equal(row.Ordered, row.Pull + row.Make));
        }
    }
}

public sealed class LumberScopeTests
{
    private static readonly Guid s_a = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid s_b = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    private static FulfillmentPlan PlanOf(params (Guid Variant, int Ordered, int? Available)[] rows) =>
        FulfillmentPlanner.Build(
            [.. rows.Select(row => new DemandLine("FA-1", row.Variant, "Item", "SKU", "Board", row.Ordered))],
            rows.ToDictionary(row => row.Variant, row => row.Available));

    [Fact]
    public void From_PartlyCoveredVariantWithRecipe_EstimatesOnlyTheMakeQuantity()
    {
        LumberScope scope = LumberScope.From(PlanOf((s_a, 3, 1)), new HashSet<Guid> { s_a });

        MakeItem item = Assert.Single(scope.Estimable);
        Assert.Equal(2, item.Quantity);
        Assert.False(scope.IsIncomplete);
    }

    [Fact]
    public void From_ShortageWithoutRecipe_StaysVisibleAndMarksTheScopeIncomplete()
    {
        LumberScope scope = LumberScope.From(PlanOf((s_a, 3, 1), (s_b, 2, 0)), new HashSet<Guid> { s_a });

        Assert.Equal(s_b, Assert.Single(scope.MissingRecipe).VariantId);
        Assert.Equal(2, scope.MissingRecipe[0].Quantity);
        Assert.True(scope.IsIncomplete);
    }

    [Fact]
    public void From_FullyCoveredAndUnknownRows_NeedNoLumber()
    {
        LumberScope scope = LumberScope.From(PlanOf((s_a, 2, 5), (s_b, 2, null)), new HashSet<Guid> { s_a, s_b });

        Assert.False(scope.HasMake);
        Assert.Empty(scope.Estimable);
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
    public void Headline_OneOrder_NamesTheOrderAndShipDate()
    {
        string text = PlanText.Headline([Order("FA-9", new DateOnly(2026, 12, 20))]);

        Assert.StartsWith("Order FA-9", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Headline_Batch_ShowsCountAndEarliestShipDate()
    {
        string text = PlanText.Headline([Order("A", new DateOnly(2026, 12, 20)), Order("B", new DateOnly(2026, 12, 5)), Order("C", new DateOnly(2026, 12, 9))]);

        Assert.StartsWith("3 orders", text, StringComparison.Ordinal);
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
}
