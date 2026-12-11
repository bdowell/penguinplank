using PenguinPlank.Contracts.Sales;
using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.UnitTests.Web;

public sealed class ReconciliationSummaryTests
{
    [Fact]
    public void Count_MixedLines_PlacesEachLineInOneBucket()
    {
        EventReconciliationLineResponse[] lines =
        [
            Line(variance: null, isResolved: false, requiresCount: true),
            Line(variance: 0, isResolved: false, requiresCount: true),
            Line(variance: -2, isResolved: false, requiresCount: false),
            Line(variance: 1, isResolved: false, requiresCount: false),
            Line(variance: -3, isResolved: true, requiresCount: false),
            Line(variance: 0, isResolved: false, requiresCount: false),
            Line(variance: 0, isResolved: true, requiresCount: false),
        ];

        ReconciliationCounts counts = ReconciliationSummary.Count(lines);

        Assert.Equal(new ReconciliationCounts(NotCounted: 2, ToResolve: 2, Resolved: 1, Matches: 2), counts);
        Assert.Equal(lines.Length, counts.NotCounted + counts.ToResolve + counts.Resolved + counts.Matches);
    }

    [Fact]
    public void Count_NoLines_ReturnsZeroes()
    {
        ReconciliationCounts counts = ReconciliationSummary.Count([]);

        Assert.Equal(new ReconciliationCounts(0, 0, 0, 0), counts);
    }

    private static EventReconciliationLineResponse Line(int? variance, bool isResolved, bool requiresCount) => new()
    {
        VariantId = Guid.NewGuid(),
        OpeningQuantity = 5,
        Receipts = 0,
        TransfersIn = 0,
        RestockedReturns = 0,
        Sales = -1,
        TransfersOut = 0,
        Donations = 0,
        Damage = 0,
        Corrections = 0,
        ExpectedEndingQuantity = 4,
        CountedQuantity = variance is null ? null : 4 + variance,
        Variance = variance,
        IsResolved = isResolved,
        RequiresCount = requiresCount,
    };
}
