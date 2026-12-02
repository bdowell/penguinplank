using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.UnitTests.Inventory;

public sealed class InventoryPoliciesTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(500)]
    public void ValidateWholePositive_PositiveInt_Succeeds(int quantity)
    {
        Assert.True(MovementQuantityPolicy.ValidateWholePositive(quantity).IsSuccess);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void ValidateWholePositive_ZeroOrNegativeInt_Rejects(int quantity)
    {
        Result result = MovementQuantityPolicy.ValidateWholePositive(quantity);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData("2.0", true)]
    [InlineData("2.5", false)]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("3000000000", false)]
    public void ValidateWholePositive_DecimalPayload_RejectsFractionalAndOutOfRange(string text, bool expected)
    {
        decimal quantity = decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expected, MovementQuantityPolicy.ValidateWholePositive(quantity).IsSuccess);
    }

    [Fact]
    public void Replay_MixedLines_ReturnsSignedSum()
    {
        SignedMovementLine[] lines =
        [
            new(MovementType.Receipt, 10),
            new(MovementType.Sale, -4),
            new(MovementType.Correction, 1),
        ];

        Assert.Equal(7, BalanceProjectionPolicy.Replay(lines));
    }

    [Fact]
    public void Replay_NoLines_IsZero()
    {
        Assert.Equal(0, BalanceProjectionPolicy.Replay([]));
    }

    [Fact]
    public void Replay_Overflow_Throws()
    {
        SignedMovementLine[] lines =
        [
            new(MovementType.Receipt, int.MaxValue),
            new(MovementType.Receipt, 1),
        ];

        Assert.Throws<OverflowException>(() => BalanceProjectionPolicy.Replay(lines));
    }

    [Theory]
    [InlineData(10, 4, 6)]
    [InlineData(5, 5, 0)]
    [InlineData(3, 7, 0)]
    public void CalculateAvailable_BalanceAndAllocations_ReturnsNonNegativeRemainder(int balance, int allocated, int expected)
    {
        Assert.Equal(expected, AvailableStockPolicy.CalculateAvailable(balance, allocated));
    }

    [Fact]
    public void CalculateAvailable_NegativeInput_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AvailableStockPolicy.CalculateAvailable(-1, 0));
    }

    [Fact]
    public void ValidateSourceMatchesCurrentLocation_Match_Succeeds()
    {
        Guid location = Guid.NewGuid();

        Assert.True(PieceLocationPolicy.ValidateSourceMatchesCurrentLocation(location, location).IsSuccess);
    }

    [Fact]
    public void ValidateSourceMatchesCurrentLocation_Mismatch_Rejects()
    {
        Result result = PieceLocationPolicy.ValidateSourceMatchesCurrentLocation(Guid.NewGuid(), Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
    }

    [Fact]
    public void ValidateSourceMatchesCurrentLocation_NoCurrentLocation_Rejects()
    {
        Assert.True(PieceLocationPolicy.ValidateSourceMatchesCurrentLocation(null, Guid.NewGuid()).IsFailure);
    }
}
