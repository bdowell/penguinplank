using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;

namespace UnitTests.Sales;

/// <summary>
/// Unit tests for <see cref="ReturnRequestPolicy"/> and <see cref="ReturnDispositionNames"/>: which Location and reason
/// each disposition accepts, the refund rounding, and the serialized piece state a return needs (requirements 10.1,
/// 10.3 to 10.6).
/// </summary>
public sealed class ReturnRequestPolicyTests
{
    private static readonly Guid s_location = Guid.NewGuid();

    [Theory]
    [InlineData("Restock", ReturnDisposition.Restock)]
    [InlineData(" quarantine ", ReturnDisposition.Quarantine)]
    [InlineData("SCRAP", ReturnDisposition.Scrap)]
    public void TryParse_DefinedName_IgnoresCaseAndWhitespace(string value, ReturnDisposition expected)
    {
        bool parsed = ReturnDispositionNames.TryParse(value, out ReturnDisposition disposition);

        Assert.True(parsed);
        Assert.Equal(expected, disposition);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("Discard")]
    public void TryParse_AnythingElse_IsRefused(string? value)
    {
        Assert.False(ReturnDispositionNames.TryParse(value, out _));
    }

    [Fact]
    public void ValidateSelection_RestockWithALocation_Succeeds()
    {
        Assert.True(ReturnRequestPolicy.ValidateSelection(ReturnDisposition.Restock, s_location, null).IsSuccess);
    }

    [Fact]
    public void ValidateSelection_RestockWithoutALocation_IsRefused()
    {
        Assert.Equal(ErrorCode.Validation, ReturnRequestPolicy.ValidateSelection(ReturnDisposition.Restock, null, null).Error.Code);
        Assert.Equal(
            ErrorCode.Validation,
            ReturnRequestPolicy.ValidateSelection(ReturnDisposition.Restock, Guid.Empty, null).Error.Code);
    }

    [Theory]
    [InlineData(ReturnDisposition.Quarantine)]
    [InlineData(ReturnDisposition.Scrap)]
    public void ValidateSelection_QuarantineOrScrapNamingALocation_IsRefused(ReturnDisposition disposition)
    {
        Result result = ReturnRequestPolicy.ValidateSelection(disposition, s_location, "reason");

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void ValidateSelection_QuarantineWithoutAReason_Succeeds()
    {
        Assert.True(ReturnRequestPolicy.ValidateSelection(ReturnDisposition.Quarantine, null, null).IsSuccess);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateSelection_ScrapWithoutAReason_IsRefused(string? reason)
    {
        Assert.Equal(
            ErrorCode.Validation,
            ReturnRequestPolicy.ValidateSelection(ReturnDisposition.Scrap, null, reason).Error.Code);
    }

    [Fact]
    public void ValidateSelection_ReasonLongerThanTheColumn_IsRefused()
    {
        string tooLong = new('x', ReturnRequestPolicy.MaximumReasonLength + 1);
        string longest = new('x', ReturnRequestPolicy.MaximumReasonLength);

        Assert.Equal(
            ErrorCode.Validation,
            ReturnRequestPolicy.ValidateSelection(ReturnDisposition.Scrap, null, tooLong).Error.Code);
        Assert.True(ReturnRequestPolicy.ValidateSelection(ReturnDisposition.Scrap, null, longest).IsSuccess);
    }

    [Theory]
    [InlineData(LocationType.Workshop, true)]
    [InlineData(LocationType.Event, true)]
    [InlineData(LocationType.Quarantine, false)]
    public void ValidateRestockLocation_OnlyWorkshopAndEventLocationsQualify(LocationType type, bool allowed)
    {
        Result result = ReturnRequestPolicy.ValidateRestockLocation(type);

        Assert.Equal(allowed, result.IsSuccess);
    }

    [Theory]
    [InlineData("12.345", "12.35")]
    [InlineData("0", "0")]
    [InlineData("0.004", "0")]
    [InlineData("7.5", "7.5")]
    public void NormalizeRefund_ValidAmount_RoundsToWholeCents(string amount, string expected)
    {
        Result<decimal> result = ReturnRequestPolicy.NormalizeRefund(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture));

        Assert.True(result.IsSuccess);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), result.Value);
    }

    [Fact]
    public void NormalizeRefund_MissingNegativeOrHuge_IsRefused()
    {
        Assert.Equal(ErrorCode.Validation, ReturnRequestPolicy.NormalizeRefund(null).Error.Code);
        Assert.Equal(ErrorCode.Validation, ReturnRequestPolicy.NormalizeRefund(-0.01m).Error.Code);
        Assert.Equal(
            ErrorCode.Validation,
            ReturnRequestPolicy.NormalizeRefund(SaleTotalsCalculator.MaximumAmount + 1m).Error.Code);
    }

    [Theory]
    [InlineData(SaleDisposition.Sold, true)]
    [InlineData(SaleDisposition.None, false)]
    [InlineData(SaleDisposition.Returned, false)]
    public void ValidatePieceIsSold_OnlyASoldPieceCanBeReturned(SaleDisposition disposition, bool allowed)
    {
        Result result = ReturnRequestPolicy.ValidatePieceIsSold(disposition);

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(ErrorCode.SerializedPieceUnavailable, result.Error.Code);
        }
    }
}
