using PenguinPlank.Domain.Integrations;
namespace UnitTests.ShopifySync;

public sealed class ShopifyOrderPolicyTests
{
    private static readonly Guid s_board = Guid.NewGuid();
    private static readonly Guid s_tray = Guid.NewGuid();
    private static readonly DateTimeOffset s_monday = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, 1, 1, 1)] // Available 0, one reserved and on hand: one reserved unit can be pulled.
    [InlineData(2, 1, 3, 1)]
    [InlineData(0, 3, 1, 1)] // Shopify reserves more than is on hand.
    [InlineData(-2, 3, 1, 1)] // Oversold: available is below zero, the reserved units are what is on hand.
    [InlineData(1, 2, 1, 0)] // The one unit on hand is the available one.
    [InlineData(0, 0, 2, 0)]
    public void Supported_IsReservedUnitsThatArePhysicallyOnHand(int available, int committed, int onHand, int expected)
    {
        Assert.Equal(expected, ShopifyReservationPolicy.Supported(new WorkshopStockCounts(available, committed, onHand)));
    }

    [Fact]
    public void Supported_AnyCountUnknown_IsUnknown()
    {
        Assert.Null(ShopifyReservationPolicy.Supported(new WorkshopStockCounts(0, null, 1)));
        Assert.Null(ShopifyReservationPolicy.Supported(new WorkshopStockCounts(0, 1, null)));
        Assert.Null(ShopifyReservationPolicy.Supported(new WorkshopStockCounts(null, 1, 1)));
    }

    [Fact]
    public void Allocate_AvailableZeroCommittedOne_GivesTheReservedUnitToTheOrder()
    {
        ReservationPlan plan = ShopifyReservationPolicy.Allocate(
            Stock(s_board, available: 0, committed: 1, onHand: 1),
            [Demand("shopify:a", s_board, 1, null, s_monday)]);

        Assert.Equal(1, plan.Units[("shopify:a", s_board)]);
        VariantReservation variant = plan.Variants[s_board];
        Assert.Equal((1, 1, 0, 1, 1), (variant.OnHand, variant.Committed, variant.Available, variant.Supported, variant.Demand));
        Assert.Empty(variant.Notes);
    }

    [Fact]
    public void Allocate_CommitmentsExceedOnHand_OnlyOnHandUnitsAreGivenEarliestDeadlineFirst()
    {
        ReservationPlan plan = ShopifyReservationPolicy.Allocate(
            Stock(s_board, available: 0, committed: 3, onHand: 1),
            [
                Demand("shopify:late", s_board, 1, new DateOnly(2026, 12, 20), s_monday),
                Demand("shopify:soon", s_board, 1, new DateOnly(2026, 12, 10), s_monday.AddDays(1)),
                Demand("shopify:undated", s_board, 1, null, s_monday.AddDays(-5)),
            ]);

        Assert.Equal(1, plan.Units[("shopify:soon", s_board)]);
        Assert.False(plan.Units.ContainsKey(("shopify:late", s_board)));
        Assert.False(plan.Units.ContainsKey(("shopify:undated", s_board)));
        Assert.Contains(plan.Variants[s_board].Notes, note => note.Contains("only 1 are on hand", StringComparison.Ordinal));
        Assert.Contains(plan.Variants[s_board].Notes, note => note.Contains("need 3", StringComparison.Ordinal));
    }

    [Fact]
    public void Allocate_UndatedOrders_OlderOrderFirst()
    {
        ReservationPlan plan = ShopifyReservationPolicy.Allocate(
            Stock(s_board, available: 0, committed: 2, onHand: 1),
            [
                Demand("shopify:newer", s_board, 1, null, s_monday),
                Demand("shopify:older", s_board, 1, null, s_monday.AddDays(-3)),
            ]);

        Assert.Equal(1, plan.Units[("shopify:older", s_board)]);
        Assert.False(plan.Units.ContainsKey(("shopify:newer", s_board)));
    }

    [Fact]
    public void Allocate_DemandOutsideThePlannedScope_StillConsumesReservedUnits()
    {
        // The held order (for example a suspected duplicate) still holds its Shopify reservation, so the planned order cannot use it.
        ReservationPlan plan = ShopifyReservationPolicy.Allocate(
            Stock(s_board, available: 0, committed: 2, onHand: 1),
            [
                Demand("shopify:held", s_board, 1, new DateOnly(2026, 12, 9), s_monday),
                Demand("shopify:planned", s_board, 1, new DateOnly(2026, 12, 11), s_monday),
            ]);

        Assert.Equal(1, plan.Units[("shopify:held", s_board)]);
        Assert.False(plan.Units.ContainsKey(("shopify:planned", s_board)));
    }

    [Fact]
    public void Allocate_CommittedBeyondKnownOrders_IsExplainedAndNotGiven()
    {
        ReservationPlan plan = ShopifyReservationPolicy.Allocate(
            Stock(s_board, available: 0, committed: 3, onHand: 3),
            [Demand("shopify:a", s_board, 1, null, s_monday)]);

        Assert.Equal(1, plan.Units[("shopify:a", s_board)]);
        Assert.Contains(plan.Variants[s_board].Notes, note => note.Contains("2 reserved units belong to orders not read here", StringComparison.Ordinal));
    }

    [Fact]
    public void Allocate_CountsNotSynced_GivesNothingAndSaysWhy()
    {
        ReservationPlan plan = ShopifyReservationPolicy.Allocate(
            new Dictionary<Guid, WorkshopStockCounts> { [s_board] = new(0, null, null) },
            [Demand("shopify:a", s_board, 1, null, s_monday), Demand("shopify:b", s_tray, 1, null, s_monday)]);

        Assert.Empty(plan.Units);
        Assert.Null(plan.Variants[s_board].Supported);
        Assert.Null(plan.Variants[s_tray].Supported);
        Assert.Contains("Refresh Shopify", plan.Variants[s_tray].Notes[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Allocate_SplitsAcrossOrdersAndNeverGivesMoreThanSupported()
    {
        ReservationPlan plan = ShopifyReservationPolicy.Allocate(
            Stock(s_board, available: 1, committed: 3, onHand: 4),
            [
                Demand("shopify:a", s_board, 2, new DateOnly(2026, 12, 9), s_monday),
                Demand("faire:b", s_board, 2, new DateOnly(2026, 12, 10), s_monday),
            ]);

        Assert.Equal(2, plan.Units[("shopify:a", s_board)]);
        Assert.Equal(1, plan.Units[("faire:b", s_board)]);
        Assert.Equal(3, plan.Units.Values.Sum());
    }

    [Theory]
    [InlineData("PENDING", true)]
    [InlineData("authorized", true)]
    [InlineData("PARTIALLY_PAID", true)]
    [InlineData("EXPIRED", true)]
    [InlineData("PAID", false)]
    [InlineData("PARTIALLY_REFUNDED", false)]
    [InlineData(null, false)]
    public void IsPaymentPending_FlagsIncompletePayments(string? status, bool expected)
    {
        Assert.Equal(expected, ShopifyOrderReviewPolicy.IsPaymentPending(status));
    }

    [Fact]
    public void FindFaireDuplicate_NameMatchesAFaireOrderNumber_NamesIt()
    {
        (bool suspected, string? number) = ShopifyOrderReviewPolicy.FindFaireDuplicate("#PVS5XPKGAX", null, "web", ["ABC", "PVS5XPKGAX"]);

        Assert.True(suspected);
        Assert.Equal("PVS5XPKGAX", number);
    }

    [Theory]
    [InlineData("wholesale, Faire", null)]
    [InlineData(null, "faire-app")]
    public void FindFaireDuplicate_TagOrSourceMentionsFaire_IsSuspectedWithoutANumber(string? tags, string? source)
    {
        (bool suspected, string? number) = ShopifyOrderReviewPolicy.FindFaireDuplicate("#1042", tags, source, ["ABC"]);

        Assert.True(suspected);
        Assert.Null(number);
    }

    [Fact]
    public void FindFaireDuplicate_UnrelatedOrder_IsNotSuspected()
    {
        Assert.Equal((false, (string?)null), ShopifyOrderReviewPolicy.FindFaireDuplicate("#1042", "gift", "web", ["ABC"]));
    }

    [Fact]
    public void ProductionImpact_Cancelled_FlagsEveryBatch()
    {
        IReadOnlyList<(Guid VariantId, string Message)> impact = ShopifyOrderReviewPolicy.ProductionImpact(
            ShopifyOrderClosure.Cancelled, new Dictionary<Guid, int>(), new Dictionary<Guid, int> { [s_board] = 2 });

        Assert.Equal(s_board, Assert.Single(impact).VariantId);
        Assert.Contains("Cancelled in Shopify, but 2 units are in production", impact[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionImpact_QuantityReduced_FlagsTheDifference()
    {
        IReadOnlyList<(Guid VariantId, string Message)> impact = ShopifyOrderReviewPolicy.ProductionImpact(
            ShopifyOrderClosure.Open, new Dictionary<Guid, int> { [s_board] = 1, [s_tray] = 2 }, new Dictionary<Guid, int> { [s_board] = 3, [s_tray] = 2 });

        Assert.Contains("Shopify now needs 1, but 3 units are in production", Assert.Single(impact).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionImpact_Fulfilled_IsNotFlagged()
    {
        Assert.Empty(ShopifyOrderReviewPolicy.ProductionImpact(
            ShopifyOrderClosure.Fulfilled, new Dictionary<Guid, int>(), new Dictionary<Guid, int> { [s_board] = 1 }));
    }

    private static Dictionary<Guid, WorkshopStockCounts> Stock(Guid variant, int available, int committed, int onHand) =>
        new() { [variant] = new WorkshopStockCounts(available, committed, onHand) };

    private static ReservationDemand Demand(string key, Guid variant, int units, DateOnly? shipBy, DateTimeOffset ordered) =>
        new(key, variant, units, shipBy, ordered, key);
}
