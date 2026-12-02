using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;

namespace UnitTests.Sales;

/// <summary>Unit tests for <see cref="EventReconciliationPolicy"/> (requirements 12.1 to 12.4).</summary>
public sealed class EventReconciliationPolicyTests
{
    [Fact]
    public void CalculateExpectedEndingQuantity_MixedMovements_AddsSignedNet()
    {
        var totals = new SignedMovementTotals(
            Receipts: 0, TransfersIn: 10, RestockedReturns: 1, Sales: -4, TransfersOut: -2, Donations: -1, Damage: -1, Corrections: 2);

        Assert.Equal(5 + 5, EventReconciliationPolicy.CalculateExpectedEndingQuantity(5, totals));
    }

    [Fact]
    public void CalculateExpectedEndingQuantity_NoMovements_ReturnsOpening()
    {
        Assert.Equal(7, EventReconciliationPolicy.CalculateExpectedEndingQuantity(7, SignedMovementTotals.Empty));
    }

    [Theory]
    [InlineData(8, 10, -2)]
    [InlineData(10, 10, 0)]
    [InlineData(12, 10, 2)]
    public void CalculateVariance_CountVersusExpected_IsCountedMinusExpected(int counted, int expected, int variance)
    {
        Assert.Equal(variance, EventReconciliationPolicy.CalculateVariance(counted, expected));
    }

    [Fact]
    public void ValidateCloseAllowed_Empty_Succeeds()
    {
        var perVariant = new Dictionary<Guid, (int Variance, bool HasResolution)>();

        Assert.True(EventReconciliationPolicy.ValidateCloseAllowed(perVariant).IsSuccess);
    }

    [Fact]
    public void ValidateCloseAllowed_ZeroVarianceAndResolvedNonzero_Succeeds()
    {
        var perVariant = new Dictionary<Guid, (int Variance, bool HasResolution)>
        {
            [Guid.NewGuid()] = (0, false),
            [Guid.NewGuid()] = (-3, true),
        };

        Assert.True(EventReconciliationPolicy.ValidateCloseAllowed(perVariant).IsSuccess);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void ValidateCloseAllowed_UnresolvedNonzeroVariance_ReturnsVarianceUnresolved(int variance)
    {
        var perVariant = new Dictionary<Guid, (int Variance, bool HasResolution)>
        {
            [Guid.NewGuid()] = (0, false),
            [Guid.NewGuid()] = (variance, false),
        };

        Result result = EventReconciliationPolicy.ValidateCloseAllowed(perVariant);

        Assert.Equal(ErrorCode.VarianceUnresolved, result.Error.Code);
    }
}
