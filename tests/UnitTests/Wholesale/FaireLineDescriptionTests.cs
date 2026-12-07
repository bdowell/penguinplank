using PenguinPlank.Application.Wholesale;

namespace PenguinPlank.UnitTests.Wholesale;

public sealed class FaireLineDescriptionTests
{
    [Fact]
    public void Build_VariantWoods_UsesThemInOrderAndIgnoresTheRecipe()
    {
        string? description = FaireLineDescription.Build("Bread Board", ["Walnut", "Maple"], ["Cherry"]);

        Assert.Equal("Bread Board — Walnut, Maple", description);
    }

    [Fact]
    public void Build_NoVariantWoods_FallsBackToTheRecipeWoods()
    {
        Assert.Equal("Bread Board — Cherry (4/4)", FaireLineDescription.Build("Bread Board", [], ["Cherry (4/4)"]));
    }

    [Fact]
    public void Build_RepeatedOrBlankWoods_ListsEachWoodOnce()
    {
        Assert.Equal("Board — Cherry", FaireLineDescription.Build(" Board ", [], ["Cherry", "cherry", " "]));
    }

    [Fact]
    public void Build_NoWoodKnown_IsTheProductNameAlone()
    {
        Assert.Equal("Cheese Board", FaireLineDescription.Build("Cheese Board", [], []));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Build_NoProductName_IsNull(string? productName)
    {
        Assert.Null(FaireLineDescription.Build(productName, ["Walnut"], []));
    }
}
