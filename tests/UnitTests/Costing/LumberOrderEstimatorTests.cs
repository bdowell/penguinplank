using PenguinPlank.Application.Costing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;

namespace PenguinPlank.UnitTests.Costing;

public sealed class LumberOrderEstimatorTests
{
    [Fact]
    public void Estimate_MultipleProducts_AggregatesByWoodAndPrice()
    {
        LumberOrderItem first = Item(2, 20, 10);
        LumberOrderItem second = Item(1, 0, 10);

        Result<IReadOnlyList<LumberRequirement>> result = LumberOrderEstimator.Estimate([first, second]);

        Assert.True(result.IsSuccess);
        LumberRequirement requirement = Assert.Single(result.Value);
        Assert.Equal(3.4m, requirement.BoardFeet, 6);
        Assert.Equal(34m, requirement.Cost, 6);
    }

    [Fact]
    public void Estimate_UnpricedStrip_RejectsRatherThanTreatingAsFree()
    {
        LumberOrderItem item = Item(1, 0, null);
        Assert.True(LumberOrderEstimator.Estimate([item]).IsFailure);
        item.Strips[0].Strip.PricePerBoardFoot = 0;
        Assert.True(LumberOrderEstimator.Estimate([item]).IsSuccess);
    }

    [Fact]
    public void Estimate_EmptyOrderAndInvalidRecipe_ReturnValidationFailure()
    {
        Assert.True(LumberOrderEstimator.Estimate([]).IsFailure);
        LumberOrderItem item = Item(1, 0, 1);
        item.Recipe.WidthInches = 11;
        Assert.True(LumberOrderEstimator.Estimate([item]).IsFailure);
        Assert.True(LumberOrderEstimator.Estimate([Item(0, 0, 1)]).IsFailure);
    }

    [Fact]
    public void Estimate_ExcessiveResult_ReturnsValidationFailure()
    {
        LumberOrderItem item = Item(int.MaxValue, 99999999m, 9999999999999m);
        item.Recipe.LengthInches = 99999999m;
        item.Recipe.WidthInches = 99999999m;
        item.Recipe.ThicknessInches = 99999999m;
        item.Strips[0].Strip.WidthInches = 99999999m;
        item.Strips[0].Strip.Count = 1;

        Assert.True(LumberOrderEstimator.Estimate([item]).IsFailure);
    }

    [Fact]
    public void Estimate_IndividuallyRepresentableGroupsWithOverflowingTotal_ReturnsValidationFailure()
    {
        LumberOrderItem first = Item(42_000_000, 0, 9_999_999_999_999m);
        first.Recipe.LengthInches = 99_999_999m;
        first.Recipe.ThicknessInches = 12;
        LumberOrderItem second = Item(42_000_000, 0, 9_999_999_999_999m);
        second.Recipe.LengthInches = 99_999_999m;
        second.Recipe.ThicknessInches = 12;
        second = second with { Strips = [new NamedRecipeStrip(second.Strips[0].Strip, "Walnut")] };

        Assert.True(LumberOrderEstimator.Estimate([first]).IsSuccess);
        Assert.True(LumberOrderEstimator.Estimate([second]).IsSuccess);
        Assert.True(LumberOrderEstimator.Estimate([first, second]).IsFailure);
    }

    private static LumberOrderItem Item(int quantity, decimal waste, decimal? price)
    {
        var recipe = new LumberRecipe
        {
            VariantId = Guid.NewGuid(),
            Grain = LumberGrain.Edge,
            LengthInches = 12,
            WidthInches = 12,
            ThicknessInches = 1,
            WastePercent = waste,
        };
        var strip = new LumberRecipeStrip { WoodSpeciesId = Guid.NewGuid(), Count = 2, WidthInches = 6, PricePerBoardFoot = price };
        return new LumberOrderItem(recipe, [new NamedRecipeStrip(strip, "Maple")], quantity);
    }
}
