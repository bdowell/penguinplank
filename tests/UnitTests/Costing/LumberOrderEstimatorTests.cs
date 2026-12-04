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
    public void Estimate_RecipeWithTwoParts_SumsTheBoardFeetOfEveryPart()
    {
        // Base: 18 x 1 x 12 in maple, one piece, 10% waste = 1.65 board feet.
        // Top: 18 x 0.75 x 12 in walnut, two pieces, no waste = 2.25 board feet.
        LumberOrderItem item = Recipe(
            3,
            PartOf("Base", 1, 18, 12, 1, 10, Strip("Maple", 2, 6, 10)),
            PartOf("Top", 2, 18, 12, 0.75m, 0, Strip("Walnut", 1, 12, 20)));

        Result<IReadOnlyList<LumberRequirement>> result = LumberOrderEstimator.Estimate([item]);

        Assert.True(result.IsSuccess);
        LumberRequirement maple = result.Value.Single(requirement => requirement.Wood == "MAPLE");
        LumberRequirement walnut = result.Value.Single(requirement => requirement.Wood == "WALNUT");
        Assert.Equal(4.95m, maple.BoardFeet, 6);
        Assert.Equal(49.5m, maple.Cost, 6);
        Assert.Equal(6.75m, walnut.BoardFeet, 6);
        Assert.Equal(135m, walnut.Cost, 6);
    }

    [Fact]
    public void Estimate_PartsOfTheSameWoodAndPrice_AreCombinedIntoOneRequirement()
    {
        LumberOrderItem item = Recipe(
            1,
            PartOf("Base", 1, 12, 12, 1, 0, Strip("Maple", 1, 12, 10)),
            PartOf("Top", 1, 12, 12, 1, 0, Strip("maple", 1, 12, 10)));

        Result<IReadOnlyList<LumberRequirement>> result = LumberOrderEstimator.Estimate([item]);

        LumberRequirement requirement = Assert.Single(result.Value);
        Assert.Equal(2m, requirement.BoardFeet, 6);
    }

    [Fact]
    public void Estimate_OrderQuantityTimesPartQuantity_OverflowingAnInteger_ReturnsValidationFailure()
    {
        LumberOrderItem item = Recipe(int.MaxValue, PartOf("Base", 100, 12, 12, 1, 0, Strip("Maple", 1, 12, 1)));

        Result<IReadOnlyList<LumberRequirement>> result = LumberOrderEstimator.Estimate([item]);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Estimate_OnePartUnpriced_RejectsRatherThanTreatingAsFree()
    {
        LumberOrderItem item = Recipe(
            1,
            PartOf("Base", 1, 12, 12, 1, 0, Strip("Maple", 1, 12, 10)),
            PartOf("Top", 1, 12, 12, 1, 0, Strip("Walnut", 1, 12, null)));

        Assert.True(LumberOrderEstimator.Estimate([item]).IsFailure);
    }

    [Fact]
    public void Estimate_UnpricedStrip_RejectsRatherThanTreatingAsFree()
    {
        LumberOrderItem item = Item(1, 0, null);

        Assert.True(LumberOrderEstimator.Estimate([item]).IsFailure);
        item.Parts[0].Strips[0].Strip.PricePerBoardFoot = 0;
        Assert.True(LumberOrderEstimator.Estimate([item]).IsSuccess);
    }

    [Fact]
    public void Estimate_EmptyOrderAndInvalidRecipe_ReturnValidationFailure()
    {
        Assert.True(LumberOrderEstimator.Estimate([]).IsFailure);
        LumberOrderItem item = Item(1, 0, 1);
        item.Parts[0].Part.WidthInches = 11;
        Assert.True(LumberOrderEstimator.Estimate([item]).IsFailure);
        Assert.True(LumberOrderEstimator.Estimate([Item(0, 0, 1)]).IsFailure);
    }

    [Fact]
    public void Estimate_ExcessiveResult_ReturnsValidationFailure()
    {
        LumberOrderItem item = Item(int.MaxValue, 99999999m, 9999999999999m);
        NamedRecipePart part = item.Parts[0];
        part.Part.LengthInches = 99999999m;
        part.Part.WidthInches = 99999999m;
        part.Part.ThicknessInches = 99999999m;
        part.Strips[0].Strip.WidthInches = 99999999m;
        part.Strips[0].Strip.Count = 1;

        Assert.True(LumberOrderEstimator.Estimate([item]).IsFailure);
    }

    [Fact]
    public void Estimate_IndividuallyRepresentableGroupsWithOverflowingTotal_ReturnsValidationFailure()
    {
        LumberOrderItem first = Item(42_000_000, 0, 9_999_999_999_999m);
        first.Parts[0].Part.LengthInches = 99_999_999m;
        first.Parts[0].Part.ThicknessInches = 12;
        LumberOrderItem second = Item(42_000_000, 0, 9_999_999_999_999m);
        second.Parts[0].Part.LengthInches = 99_999_999m;
        second.Parts[0].Part.ThicknessInches = 12;
        second = second with { Parts = [second.Parts[0] with { Strips = [new NamedRecipeStrip(second.Parts[0].Strips[0].Strip, "Walnut")] }] };

        Assert.True(LumberOrderEstimator.Estimate([first]).IsSuccess);
        Assert.True(LumberOrderEstimator.Estimate([second]).IsSuccess);
        Assert.True(LumberOrderEstimator.Estimate([first, second]).IsFailure);
    }

    private static LumberOrderItem Item(int quantity, decimal waste, decimal? price) =>
        Recipe(quantity, PartOf("Main", 1, 12, 12, 1, waste, Strip("Maple", 2, 6, price)));

    private static LumberOrderItem Recipe(int quantity, params NamedRecipePart[] parts) =>
        new(new LumberRecipe { VariantId = Guid.NewGuid() }, parts, quantity);

    private static NamedRecipePart PartOf(
        string name, int pieces, decimal length, decimal width, decimal thickness, decimal waste, params NamedRecipeStrip[] strips) =>
        new(
            new LumberRecipePart
            {
                Name = name,
                Quantity = pieces,
                Grain = LumberGrain.Edge,
                LengthInches = length,
                WidthInches = width,
                ThicknessInches = thickness,
                WastePercent = waste,
            },
            strips);

    private static NamedRecipeStrip Strip(string wood, int count, decimal width, decimal? price) =>
        new(new LumberRecipeStrip { WoodSpeciesId = Guid.NewGuid(), Count = count, WidthInches = width, PricePerBoardFoot = price }, wood);
}
