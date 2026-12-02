using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Sales;

namespace UnitTests.Sales;

/// <summary>Unit tests for the pure sales policies (requirements 9.6, 9.10, 9.11, 10.2, 10.10, 10.11).</summary>
public sealed class SalesPoliciesTests
{
    [Fact]
    public void Validate_DiscountEqualToGross_Succeeds()
    {
        Result result = SaleLineValidationPolicy.Validate(10m, 20m, 0m, 2);

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData(-0.01, 0, 0, 1)]
    [InlineData(10, -1, 0, 1)]
    [InlineData(10, 0, -0.01, 1)]
    [InlineData(10, 20.01, 0, 2)]
    [InlineData(10, 0, 0, 0)]
    [InlineData(10, 0, 0, -1)]
    public void Validate_InvalidLine_ReturnsValidation(double price, double discount, double tax, int quantity)
    {
        Result result = SaleLineValidationPolicy.Validate((decimal)price, (decimal)discount, (decimal)tax, quantity);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData("1.005", "1.01")]
    [InlineData("-1.005", "-1.01")]
    [InlineData("1.004", "1.00")]
    [InlineData("2.5", "2.50")]
    public void RoundToCents_Midpoint_RoundsAwayFromZero(string amount, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            SaleMoneyRounding.RoundToCents(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData(3, 0, 3)]
    [InlineData(1, 2, 3)]
    public void ValidateWithinSoldQuantity_WithinSold_Succeeds(int requested, int returned, int sold)
    {
        Assert.True(ReturnQuantityPolicy.ValidateWithinSoldQuantity(requested, returned, sold).IsSuccess);
    }

    [Theory]
    [InlineData(4, 0, 3)]
    [InlineData(2, 2, 3)]
    public void ValidateWithinSoldQuantity_Exceeds_ReturnsReturnExceedsSoldQuantity(int requested, int returned, int sold)
    {
        Result result = ReturnQuantityPolicy.ValidateWithinSoldQuantity(requested, returned, sold);

        Assert.Equal(ErrorCode.ReturnExceedsSoldQuantity, result.Error.Code);
    }

    [Fact]
    public void ValidateWithinSoldQuantity_ZeroRequested_ReturnsValidation()
    {
        Result result = ReturnQuantityPolicy.ValidateWithinSoldQuantity(0, 0, 3);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void CalculateReversibleQuantities_PartiallyReturned_ReturnsSoldMinusReturned()
    {
        SaleLineSnapshot[] lines = [new(5, 2), new(1, 0), new(3, 3)];

        Result<IReadOnlyList<int>> result = SaleReversalPolicy.CalculateReversibleQuantities(lines, false);

        Assert.Equal([3, 1, 0], result.Value);
    }

    [Fact]
    public void CalculateReversibleQuantities_AlreadyReversed_ReturnsSaleAlreadyReversed()
    {
        Result<IReadOnlyList<int>> result = SaleReversalPolicy.CalculateReversibleQuantities([new(1, 0)], true);

        Assert.Equal(ErrorCode.SaleAlreadyReversed, result.Error.Code);
    }

    [Fact]
    public void CalculateReversibleQuantities_ReturnedExceedsSold_ReturnsValidation()
    {
        Result<IReadOnlyList<int>> result = SaleReversalPolicy.CalculateReversibleQuantities([new(1, 2)], false);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData(40, 0, -40)]
    [InlineData(40, 10.01, -29.99)]
    [InlineData(40, 40, 0)]
    [InlineData(40, 55, 0)]
    public void CalculateReversedAmount_GrandTotalLessRefunds_IsNeverPositive(double grandTotal, double refundedTotal, double expected)
    {
        decimal amount = SaleReversalPolicy.CalculateReversedAmount((decimal)grandTotal, (decimal)refundedTotal);

        Assert.Equal((decimal)expected, amount);
    }

    [Theory]
    [InlineData(SaleDisposition.None, true)]
    [InlineData(SaleDisposition.Returned, true)]
    [InlineData(SaleDisposition.Sold, false)]
    public void ValidateCanSell_ByDisposition_AllowsOnlyWhenNotSold(SaleDisposition current, bool allowed)
    {
        Result result = SaleDispositionPolicy.ValidateCanSell(current);

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
        }
    }

    [Fact]
    public void ValidateSingleActiveSold_TwoSold_Fails()
    {
        SaleDisposition[] dispositions = [SaleDisposition.Sold, SaleDisposition.Returned, SaleDisposition.Sold];

        Assert.True(SaleDispositionPolicy.ValidateSingleActiveSold(dispositions).IsFailure);
    }

    [Fact]
    public void ValidateSingleActiveSold_OneSold_Succeeds()
    {
        SaleDisposition[] dispositions = [SaleDisposition.Returned, SaleDisposition.Sold];

        Assert.True(SaleDispositionPolicy.ValidateSingleActiveSold(dispositions).IsSuccess);
    }
}
