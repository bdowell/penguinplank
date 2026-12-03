using PenguinPlank.Domain.Costing;

namespace PenguinPlank.UnitTests.Costing;

public sealed class LumberRecipePolicyTests
{
    [Theory]
    [InlineData(LumberGrain.Face)]
    [InlineData(LumberGrain.Edge)]
    [InlineData(LumberGrain.End)]
    public void Validate_CompleteRecipe_AcceptsEachGrain(LumberGrain grain)
    {
        LumberRecipe recipe = Recipe();
        recipe.Grain = grain;

        Assert.True(LumberRecipePolicy.Validate(recipe, Strips()).IsSuccess);
    }

    [Fact]
    public void Validate_WoodGroupsDoNotFillWidth_RejectsRecipe()
    {
        LumberRecipeStrip[] strips = Strips();
        strips[1].Count = 1;

        Assert.True(LumberRecipePolicy.Validate(Recipe(), strips).IsFailure);
        strips[1].Count = 3;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), strips).IsFailure);
    }

    [Fact]
    public void Validate_UnpricedOrFreeWood_AllowsRecipe()
    {
        LumberRecipeStrip[] strips = Strips();
        strips[0].PricePerBoardFoot = null;
        strips[1].PricePerBoardFoot = 0;

        Assert.True(LumberRecipePolicy.Validate(Recipe(), strips).IsSuccess);
    }

    [Fact]
    public void Validate_MissingWoodOrStrips_RejectsRecipe()
    {
        Assert.True(LumberRecipePolicy.Validate(Recipe(), []).IsFailure);
        LumberRecipeStrip[] strips = Strips();
        strips[0].WoodSpeciesId = Guid.Empty;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), strips).IsFailure);
    }

    [Fact]
    public void Validate_InvalidOrUnrepresentableValues_RejectsRecipe()
    {
        LumberRecipe recipe = Recipe();
        recipe.Grain = (LumberGrain)99;
        Assert.True(LumberRecipePolicy.Validate(recipe, Strips()).IsFailure);
        recipe = Recipe();
        recipe.LengthInches = 12.00001m;
        Assert.True(LumberRecipePolicy.Validate(recipe, Strips()).IsFailure);
        recipe = Recipe();
        recipe.WastePercent = -1;
        Assert.True(LumberRecipePolicy.Validate(recipe, Strips()).IsFailure);
        recipe = Recipe();
        recipe.WidthInches = 100000000m;
        Assert.True(LumberRecipePolicy.Validate(recipe, Strips()).IsFailure);
        LumberRecipeStrip[] strips = Strips();
        strips[0].PricePerBoardFoot = 1.0000001m;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), strips).IsFailure);
        strips[0].PricePerBoardFoot = -1;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), strips).IsFailure);
        strips[0].PricePerBoardFoot = null;
        strips[0].Count = 0;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), strips).IsFailure);
    }

    private static LumberRecipe Recipe() => new()
    {
        VariantId = Guid.NewGuid(),
        Grain = LumberGrain.Edge,
        LengthInches = 18,
        WidthInches = 12,
        ThicknessInches = 1.25m,
        WastePercent = 20,
    };

    private static LumberRecipeStrip[] Strips() =>
    [
        new() { WoodSpeciesId = Guid.NewGuid(), Count = 4, WidthInches = 2, PricePerBoardFoot = 10 },
        new() { WoodSpeciesId = Guid.NewGuid(), Count = 2, WidthInches = 2, PricePerBoardFoot = 5 },
    ];
}
