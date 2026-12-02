using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.UnitTests.Inventory;

public sealed class StockCommandValidatorTests
{
    private static StockLineRequest Line(int quantity, Guid? pieceId = null) =>
        new() { VariantId = Guid.NewGuid(), PieceId = pieceId, Quantity = quantity };

    [Fact]
    public void ValidateTransferLocations_SameLocation_Rejects()
    {
        Guid location = Guid.NewGuid();

        Result result = StockCommandValidator.ValidateTransferLocations(location, location);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void ValidateTransferLocations_DifferentLocations_Succeeds()
    {
        Assert.True(StockCommandValidator.ValidateTransferLocations(Guid.NewGuid(), Guid.NewGuid()).IsSuccess);
    }

    [Fact]
    public void ValidateLines_Empty_Rejects()
    {
        Assert.Equal(ErrorCode.Validation, StockCommandValidator.ValidateLines([]).Error.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ValidateLines_NonPositiveQuantity_Rejects(int quantity)
    {
        Result result = StockCommandValidator.ValidateLines([Line(quantity)]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void ValidateLines_SamePieceTwice_Rejects()
    {
        Guid pieceId = Guid.NewGuid();

        Result result = StockCommandValidator.ValidateLines([Line(1, pieceId), Line(1, pieceId)]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void ValidateLines_PositiveLines_Succeeds()
    {
        Assert.True(StockCommandValidator.ValidateLines([Line(3), Line(1, Guid.NewGuid())]).IsSuccess);
    }

    [Theory]
    [InlineData(TrackingMode.Serialized, false, 1, false)]
    [InlineData(TrackingMode.Serialized, true, 2, false)]
    [InlineData(TrackingMode.Serialized, true, 1, true)]
    [InlineData(TrackingMode.Quantity, true, 1, false)]
    [InlineData(TrackingMode.Quantity, false, 5, true)]
    public void ValidateLineForTrackingMode_AppliesModeRules(TrackingMode mode, bool hasPiece, int quantity, bool expected)
    {
        StockLineRequest line = Line(quantity, hasPiece ? Guid.NewGuid() : null);

        Assert.Equal(expected, StockCommandValidator.ValidateLineForTrackingMode(mode, line).IsSuccess);
    }

    [Theory]
    [InlineData(0, "reason")]
    [InlineData(5, null)]
    [InlineData(5, "   ")]
    public void ValidateSignedAdjustment_ZeroQuantityOrMissingReason_Rejects(int signedQuantity, string? reason)
    {
        Result result = StockCommandValidator.ValidateSignedAdjustment(Guid.NewGuid(), signedQuantity, reason);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void ValidateSignedAdjustment_NegativeQuantityWithReason_Succeeds()
    {
        Assert.True(StockCommandValidator.ValidateSignedAdjustment(Guid.NewGuid(), -2, "Recount").IsSuccess);
    }

    [Theory]
    [InlineData(MovementType.Damage, true)]
    [InlineData(MovementType.Donation, true)]
    [InlineData(MovementType.Sale, false)]
    [InlineData(MovementType.Receipt, false)]
    public void ValidateRemovalType_AllowsOnlyDamageAndDonation(MovementType type, bool expected)
    {
        Assert.Equal(expected, StockCommandValidator.ValidateRemovalType(type).IsSuccess);
    }
}
