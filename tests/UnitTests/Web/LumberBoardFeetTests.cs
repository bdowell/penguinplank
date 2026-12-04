using CsCheck;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Web.Costing;

namespace PenguinPlank.UnitTests.Web;

public sealed class LumberBoardFeetTests
{
    [Fact]
    public void ForPart_SingleStripGroupWithWaste_ReturnsFinishedVolumeTimesAllowance()
    {
        decimal? boardFeet = LumberBoardFeet.ForPart(18, 1, 1, 10, [(2, 6m)]);

        Assert.Equal(1.65m, boardFeet);
    }

    [Fact]
    public void ForPart_TwoPieces_DoublesTheBoardFeet()
    {
        decimal? one = LumberBoardFeet.ForPart(18, 0.75m, 1, 0, [(1, 12m)]);
        decimal? two = LumberBoardFeet.ForPart(18, 0.75m, 2, 0, [(1, 12m)]);

        Assert.Equal(one * 2, two);
    }

    [Theory]
    [InlineData(null, 1, 1)]
    [InlineData(0, 1, 1)]
    [InlineData(12, null, 1)]
    [InlineData(12, -1, 1)]
    [InlineData(12, 1, 0)]
    public void ForPart_MissingOrNonPositiveInput_ReturnsNull(int? length, int? thickness, int pieces)
    {
        decimal? result = LumberBoardFeet.ForPart((decimal?)length, (decimal?)thickness, pieces, 0, [(1, 12m)]);

        Assert.Null(result);
    }

    [Fact]
    public void ForPart_NoStripsOrAnIncompleteStrip_ReturnsNull()
    {
        Assert.Null(LumberBoardFeet.ForPart(12, 1, 1, 0, []));
        Assert.Null(LumberBoardFeet.ForPart(12, 1, 1, 0, [(1, null)]));
        Assert.Null(LumberBoardFeet.ForPart(12, 1, 1, 0, [(0, 6m)]));
    }

    [Fact]
    public void ForPart_NegativeWaste_ReturnsNull()
    {
        Assert.Null(LumberBoardFeet.ForPart(12, 1, 1, -1, [(1, 12m)]));
    }

    [Fact]
    public void ForPart_AnyValidPart_MatchesTheServerEstimate()
    {
        Gen.Select(
            Gen.Int[1, 400].Select(value => value / 4m),
            Gen.Int[1, 80].Select(value => value / 8m),
            Gen.Int[1, 12],
            Gen.Int[0, 500].Select(value => value / 10m),
            Gen.Int[1, 6],
            Gen.Int[1, 120].Select(value => value / 8m)).Sample(
            input =>
            {
                (decimal length, decimal thickness, int pieces, decimal waste, int count, decimal stripWidth) = input;
                decimal? preview = LumberBoardFeet.ForPart(length, thickness, pieces, waste, [(count, stripWidth)]);
                IReadOnlyList<LumberRequirement> server = LumberEstimator.Estimate(
                [
                    new LumberProduct(length, count * stripWidth, thickness, pieces, waste, [new LumberStrip("Maple", count, stripWidth, 1m)]),
                ]);
                return preview == server.Sum(requirement => requirement.BoardFeet);
            },
            iter: 1000);
    }
}
