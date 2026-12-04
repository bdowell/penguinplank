using CsCheck;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;

namespace UnitTests.Costing;

public class WoodTypePolicyTests
{
    [Theory]
    [InlineData("Maple", "0")]
    [InlineData("Black walnut", "12.5")]
    [InlineData("  Cherry  ", "7.123456")]
    public void Validate_NameAndPriceInRange_Succeeds(string name, string price)
    {
        Result result = WoodTypePolicy.Validate(name, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture));

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BlankName_RejectsWithValidation(string? name)
    {
        Result result = WoodTypePolicy.Validate(name, 5m);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Validate_NameOverMaximumLength_Rejects()
    {
        string name = new('x', WoodTypePolicy.MaximumNameLength + 1);

        Assert.True(WoodTypePolicy.Validate(name, 5m).IsFailure);
        Assert.True(WoodTypePolicy.Validate(new string('x', WoodTypePolicy.MaximumNameLength), 5m).IsSuccess);
    }

    [Fact]
    public void Validate_MissingPrice_Rejects()
    {
        Result result = WoodTypePolicy.Validate("Maple", null);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData("-0.000001")]
    [InlineData("1.0000001")]
    [InlineData("10000000000000")]
    public void Validate_PriceNegativeTooPreciseOrTooLarge_Rejects(string price)
    {
        Result result = WoodTypePolicy.Validate("Maple", decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture));

        Assert.True(result.IsFailure);
    }

    [Fact]
    public void NormalizeName_PaddedOrNull_TrimsToTheStoredForm()
    {
        Assert.Equal("Maple", WoodTypePolicy.NormalizeName("  Maple\t"));
        Assert.Equal(string.Empty, WoodTypePolicy.NormalizeName(null));
    }

    [Fact]
    public void Validate_AnyNonnegativePriceWithSixPlaces_Succeeds()
    {
        Gen.Long[0, 9_000_000_000_000_000_000L].Select(units => units / 1_000_000m).Sample(
            price => WoodTypePolicy.Validate("Maple", price).IsSuccess,
            iter: 1000);
    }

    [Fact]
    public void Validate_AnyNegativePrice_Rejects()
    {
        Gen.Long[-9_999_999_999L, -1].Select(units => units / 1_000_000m).Sample(
            price => WoodTypePolicy.Validate("Maple", price).IsFailure,
            iter: 1000);
    }
}
