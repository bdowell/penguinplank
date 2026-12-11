using System.Globalization;
using PenguinPlank.Web.Costing;

namespace PenguinPlank.UnitTests.Web;

public sealed class RecipeSharesTests
{
    [Fact]
    public void ForPart_NullPart_ReturnsNull()
    {
        int? share = RecipeShares.ForPart(null, 1.633m);

        Assert.Null(share);
    }

    [Fact]
    public void ForPart_NullTotal_ReturnsNull()
    {
        int? share = RecipeShares.ForPart(0.934m, null);

        Assert.Null(share);
    }

    [Fact]
    public void ForPart_ZeroTotal_ReturnsNull()
    {
        int? share = RecipeShares.ForPart(0.934m, 0m);

        Assert.Null(share);
    }

    [Fact]
    public void ForPart_NegativeTotal_ReturnsNull()
    {
        int? share = RecipeShares.ForPart(0.934m, -1.633m);

        Assert.Null(share);
    }

    [Theory]
    [InlineData("0.934", "1.633", 57)]
    [InlineData("0.699", "1.633", 43)]
    public void ForPart_TwoPartRecipe_ReturnsRoundedShare(string part, string total, int expected)
    {
        int? share = RecipeShares.ForPart(decimal.Parse(part, CultureInfo.InvariantCulture), decimal.Parse(total, CultureInfo.InvariantCulture));

        Assert.Equal(expected, share);
    }

    [Fact]
    public void ForPart_ExactHalf_RoundsAwayFromZero()
    {
        int? share = RecipeShares.ForPart(1m, 8m);

        Assert.Equal(13, share);
    }

    [Fact]
    public void ForPart_PartEqualToTotal_Returns100()
    {
        int? share = RecipeShares.ForPart(1.633m, 1.633m);

        Assert.Equal(100, share);
    }

    [Fact]
    public void ForPart_PartAboveTotal_ClampsTo100()
    {
        int? share = RecipeShares.ForPart(2m, 1.633m);

        Assert.Equal(100, share);
    }

    [Fact]
    public void ForPart_ZeroPart_ReturnsZero()
    {
        int? share = RecipeShares.ForPart(0m, 1.633m);

        Assert.Equal(0, share);
    }
}
