using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class VariantNameBuilderTests
{
    private static readonly string?[] s_multipleOptions = ["Large", null, " Walnut "];
    private static readonly string?[] s_blankOptions = [null, " ", ""];
    private static readonly string?[] s_defaultTitleAndRed = ["Default Title", "Red"];

    [Fact]
    public void Build_MultipleOptions_JoinsNonEmptyInOrder()
    {
        string? name = VariantNameBuilder.Build(s_multipleOptions);

        Assert.Equal("Large / Walnut", name);
    }

    [Theory]
    [InlineData("Default Title")]
    [InlineData("default title")]
    [InlineData("  DEFAULT TITLE ")]
    public void Build_SingleDefaultTitle_ReturnsNull(string value)
    {
        Assert.Null(VariantNameBuilder.Build(new string?[] { value, null, null }));
    }

    [Fact]
    public void Build_NoValues_ReturnsNull()
    {
        Assert.Null(VariantNameBuilder.Build(s_blankOptions));
    }

    [Fact]
    public void Build_DefaultTitleWithOtherValue_IsKept()
    {
        Assert.Equal("Default Title / Red", VariantNameBuilder.Build(s_defaultTitleAndRed));
    }
}
