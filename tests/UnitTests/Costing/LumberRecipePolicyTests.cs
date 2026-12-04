using PenguinPlank.Domain.Common;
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
        LumberPartDetail part = Part("Main");
        part.Part.Grain = grain;

        Assert.True(LumberRecipePolicy.Validate(Recipe(), [part]).IsSuccess);
    }

    [Fact]
    public void Validate_TwoPartsWithDifferentGrain_AcceptsRecipe()
    {
        LumberPartDetail catcher = Part("Catcher base");
        LumberPartDetail top = Part("Cutting top");
        top.Part.Grain = LumberGrain.End;
        top.Part.Quantity = 2;

        Assert.True(LumberRecipePolicy.Validate(Recipe(), [catcher, top]).IsSuccess);
    }

    [Fact]
    public void Validate_NoParts_RejectsRecipe()
    {
        Result result = LumberRecipePolicy.Validate(Recipe(), []);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Validate_MoreThanTheMaximumParts_RejectsRecipe()
    {
        LumberPartDetail[] parts = [.. Enumerable.Range(0, LumberRecipePolicy.MaximumParts + 1).Select(index => Part($"Part {index}"))];

        Assert.True(LumberRecipePolicy.Validate(Recipe(), parts).IsFailure);
        Assert.True(LumberRecipePolicy.Validate(Recipe(), parts[..LumberRecipePolicy.MaximumParts]).IsSuccess);
    }

    [Fact]
    public void Validate_DuplicatePartNames_RejectsRecipeIgnoringCaseAndPadding()
    {
        Result result = LumberRecipePolicy.Validate(Recipe(), [Part("Top"), Part("  top ")]);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BlankPartName_RejectsRecipe(string name)
    {
        Assert.True(LumberRecipePolicy.Validate(Recipe(), [Part(name)]).IsFailure);
    }

    [Fact]
    public void Validate_PartNameOverTheLimit_RejectsRecipe()
    {
        string tooLong = new('x', LumberRecipePolicy.MaximumPartNameLength + 1);

        Assert.True(LumberRecipePolicy.Validate(Recipe(), [Part(tooLong)]).IsFailure);
        Assert.True(LumberRecipePolicy.Validate(Recipe(), [Part(new string('x', LumberRecipePolicy.MaximumPartNameLength))]).IsSuccess);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(101)]
    public void Validate_PartQuantityOutsideTheRange_RejectsRecipe(int quantity)
    {
        LumberPartDetail part = Part("Main");
        part.Part.Quantity = quantity;

        Assert.True(LumberRecipePolicy.Validate(Recipe(), [part]).IsFailure);
    }

    [Fact]
    public void Validate_WoodGroupsDoNotFillWidth_RejectsTheOffendingPart()
    {
        LumberPartDetail part = Part("Base");
        part.Strips[1].Count = 1;

        Result result = LumberRecipePolicy.Validate(Recipe(), [Part("Top"), part]);

        Assert.Equal(ErrorCode.InvalidDimension, result.Error.Code);
        Assert.Contains("Base", result.Error.Message, StringComparison.Ordinal);
        part.Strips[1].Count = 3;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), [part]).IsFailure);
    }

    [Fact]
    public void Validate_AnotherPartsStripsDoNotCountTowardThisPartsWidth()
    {
        LumberPartDetail first = Part("First");
        LumberPartDetail second = Part("Second");
        second.Strips[0].Count = 1;

        Assert.True(LumberRecipePolicy.Validate(Recipe(), [first, second]).IsFailure);
    }

    [Fact]
    public void Validate_UnpricedOrFreeWood_AllowsRecipe()
    {
        LumberPartDetail part = Part("Main");
        part.Strips[0].PricePerBoardFoot = null;
        part.Strips[1].PricePerBoardFoot = 0;

        Assert.True(LumberRecipePolicy.Validate(Recipe(), [part]).IsSuccess);
    }

    [Fact]
    public void Validate_PartWithoutStripsOrWood_RejectsRecipe()
    {
        var empty = new LumberPartDetail(Part("Main").Part, []);
        LumberPartDetail noWood = Part("Main");
        noWood.Strips[0].WoodSpeciesId = Guid.Empty;

        Assert.True(LumberRecipePolicy.Validate(Recipe(), [empty]).IsFailure);
        Assert.True(LumberRecipePolicy.Validate(Recipe(), [noWood]).IsFailure);
    }

    [Fact]
    public void Validate_MissingVariant_RejectsRecipe()
    {
        var recipe = new LumberRecipe { VariantId = Guid.Empty };

        Assert.True(LumberRecipePolicy.Validate(recipe, [Part("Main")]).IsFailure);
    }

    [Fact]
    public void Validate_InvalidOrUnrepresentableValues_RejectsRecipe()
    {
        LumberPartDetail part = Part("Main");
        part.Part.Grain = (LumberGrain)99;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), [part]).IsFailure);

        part = Part("Main");
        part.Part.LengthInches = 12.00001m;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), [part]).IsFailure);

        part = Part("Main");
        part.Part.WastePercent = -1;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), [part]).IsFailure);

        part = Part("Main");
        part.Part.WidthInches = 100000000m;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), [part]).IsFailure);

        part = Part("Main");
        part.Strips[0].PricePerBoardFoot = 1.0000001m;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), [part]).IsFailure);
        part.Strips[0].PricePerBoardFoot = -1;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), [part]).IsFailure);
        part.Strips[0].PricePerBoardFoot = null;
        part.Strips[0].Count = 0;
        Assert.True(LumberRecipePolicy.Validate(Recipe(), [part]).IsFailure);
    }

    private static LumberRecipe Recipe() => new() { VariantId = Guid.NewGuid() };

    private static LumberPartDetail Part(string name) => new(
        new LumberRecipePart
        {
            Name = name,
            Quantity = 1,
            Grain = LumberGrain.Edge,
            LengthInches = 18,
            WidthInches = 12,
            ThicknessInches = 1.25m,
            WastePercent = 20,
        },
        [
            new LumberRecipeStrip { WoodSpeciesId = Guid.NewGuid(), Count = 4, WidthInches = 2, PricePerBoardFoot = 10 },
            new LumberRecipeStrip { WoodSpeciesId = Guid.NewGuid(), Count = 2, WidthInches = 2, PricePerBoardFoot = 5 },
        ]);
}
