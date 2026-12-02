using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;

namespace UnitTests.Sales;

/// <summary>
/// Unit tests for <see cref="LocationMovementTotalsCalculator"/>, <see cref="EventReconciliationLineEvaluator"/> and
/// <see cref="EventReconciliationPolicy.ValidateReconcilable"/> (requirements 12.1 to 12.4, 12.10, 12.12).
/// </summary>
public sealed class EventReconciliationEvaluatorTests
{
    [Fact]
    public void Calculate_EveryMovementType_ClassifiesWithSignAndSumsToTheLedgerBalance()
    {
        LocationMovementEntry[] entries =
        [
            new(MovementType.Transfer, true, 20),
            new(MovementType.Receipt, true, 1),
            new(MovementType.Return, true, 2),
            new(MovementType.Sale, false, 7),
            new(MovementType.Transfer, false, 3),
            new(MovementType.Donation, false, 2),
            new(MovementType.Damage, false, 1),
            new(MovementType.Correction, true, 4),
            new(MovementType.Correction, false, 1),
        ];

        SignedMovementTotals totals = LocationMovementTotalsCalculator.Calculate(entries);

        Assert.Equal(new SignedMovementTotals(1, 20, 2, -7, -3, -2, -1, 3), totals);
        Assert.Equal(13, totals.Net);
    }

    [Fact]
    public void Calculate_NoEntries_ReturnsEmptyTotals()
    {
        Assert.Equal(SignedMovementTotals.Empty, LocationMovementTotalsCalculator.Calculate([]));
    }

    [Fact]
    public void Evaluate_NotCountedWithExpectedStock_RequiresACount()
    {
        EventReconciliationLineEvaluation result = EventReconciliationLineEvaluator.Evaluate(
            0,
            new SignedMovementTotals(0, 5, 0, -2, 0, 0, 0, 0),
            null,
            null);

        Assert.Equal(3, result.ExpectedEndingQuantity);
        Assert.True(result.RequiresCount);
        Assert.Null(result.Variance);
    }

    [Fact]
    public void Evaluate_NotCountedWithNothingExpected_NeedsNoCount()
    {
        EventReconciliationLineEvaluation result = EventReconciliationLineEvaluator.Evaluate(
            0,
            new SignedMovementTotals(0, 5, 0, -5, 0, 0, 0, 0),
            null,
            null);

        Assert.False(result.RequiresCount);
    }

    [Theory]
    [InlineData(2, -1)]
    [InlineData(3, 0)]
    [InlineData(5, 2)]
    public void Evaluate_Counted_ReportsCountedMinusExpected(int counted, int variance)
    {
        EventReconciliationLineEvaluation result = EventReconciliationLineEvaluator.Evaluate(
            0,
            new SignedMovementTotals(0, 5, 0, -2, 0, 0, 0, 0),
            counted,
            null);

        Assert.Equal(variance, result.Variance);
        Assert.False(result.IsResolved);
        Assert.Equal(variance != 0, result.HasNonzeroVariance);
    }

    [Fact]
    public void Evaluate_ResolvedVarianceWhoseCorrectionApplied_ReportsTheApprovedVarianceAsResolved()
    {
        // Expected was 3, the count was 1, and the approved correction of -2 is now part of the totals.
        EventReconciliationLineEvaluation result = EventReconciliationLineEvaluator.Evaluate(
            0,
            new SignedMovementTotals(0, 5, 0, -2, 0, 0, 0, -2),
            1,
            -2);

        Assert.Equal(1, result.ExpectedEndingQuantity);
        Assert.Equal(-2, result.Variance);
        Assert.True(result.IsResolved);
    }

    [Fact]
    public void Evaluate_ResolutionAfterALaterSale_NoLongerApplies()
    {
        // A sale after the approval moves the expected quantity to 0, leaving a new difference of +1 that the old
        // approval did not cover.
        EventReconciliationLineEvaluation result = EventReconciliationLineEvaluator.Evaluate(
            0,
            new SignedMovementTotals(0, 5, 0, -3, 0, 0, 0, -2),
            1,
            -2);

        Assert.Equal(1, result.Variance);
        Assert.False(result.IsResolved);
    }

    [Theory]
    [InlineData(EventStatus.Planned, true)]
    [InlineData(EventStatus.InProgress, true)]
    [InlineData(EventStatus.Closed, false)]
    [InlineData(EventStatus.Canceled, false)]
    public void ValidateReconcilable_ByStatus_RefusesClosedAndCanceled(EventStatus status, bool allowed)
    {
        Result result = EventReconciliationPolicy.ValidateReconcilable(status);

        Assert.Equal(allowed, result.IsSuccess);
        if (status == EventStatus.Closed)
        {
            Assert.Equal(ErrorCode.EventClosed, result.Error.Code);
        }
    }
}
