using PenguinPlank.Domain.Costing;

namespace PenguinPlank.UnitTests.Costing;

public sealed class LumberEstimatorTests
{
    [Fact]
    public void Estimate_MultipleProductsAndWoods_AggregatesWasteAndQuantity()
    {
        LumberProduct[] products =
        [
            new(24, 12, 1, 2, 25, [new("Walnut", 4, 2, 10), new("Maple", 2, 2, 5)]),
            new(12, 4, 1, 1, 0, [new(" walnut ", 2, 2, 10)]),
        ];

        IReadOnlyList<LumberRequirement> result = LumberEstimator.Estimate(products);

        Assert.Equal(2, result.Count);
        Assert.Equal("MAPLE", result[0].Wood);
        Assert.Equal(5m / 3m, result[0].BoardFeet, 6);
        Assert.Equal(25m / 3m, result[0].Cost, 6);
        Assert.Equal("WALNUT", result[1].Wood);
        Assert.Equal((24m * 8m * 2m / 144m * 1.25m) + (12m * 4m / 144m), result[1].BoardFeet);
        Assert.Equal(result[1].BoardFeet * 10m, result[1].Cost);
    }

    [Fact]
    public void Estimate_DifferentPricesForSameWood_KeepsPricesSeparate()
    {
        LumberProduct[] products = [new(12, 2, 1, 1, 0, [new("Oak", 1, 1, 4), new("Oak", 1, 1, 6)])];

        IReadOnlyList<LumberRequirement> result = LumberEstimator.Estimate(products);

        Assert.Equal(2, result.Count);
        Assert.Equal(4m, result[0].PricePerBoardFoot);
        Assert.Equal(6m, result[1].PricePerBoardFoot);
    }

    [Fact]
    public void Estimate_StripWidthsDoNotMatchBoard_RejectsRecipe()
    {
        LumberProduct[] products = [new(12, 4, 1, 1, 0, [new("Oak", 1, 3, 5)])];

        Assert.Throws<ArgumentException>(() => LumberEstimator.Estimate(products));
    }

    [Theory]
    [InlineData(0, 1, 1, 1, 0)]
    [InlineData(1, 0, 1, 1, 0)]
    [InlineData(1, 1, 0, 1, 0)]
    [InlineData(1, 1, 1, 0, 0)]
    [InlineData(1, 1, 1, 1, -1)]
    public void Estimate_InvalidProduct_RejectsRecipe(int length, int width, int thickness, int quantity, int waste)
    {
        LumberProduct[] products = [new(length, width, thickness, quantity, waste, [new("Oak", 1, 1, 5)])];

        Assert.Throws<ArgumentException>(() => LumberEstimator.Estimate(products));
    }

    [Fact]
    public void Estimate_InvalidStrip_RejectsRecipe()
    {
        LumberProduct[] products = [new(12, 1, 1, 1, 0, [new("Oak", 1, 1, -1)])];

        Assert.Throws<ArgumentException>(() => LumberEstimator.Estimate(products));
    }
}
