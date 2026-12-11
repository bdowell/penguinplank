using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.UnitTests.Web;

public sealed class ReconciliationToneTests
{
    [Theory]
    [InlineData(-1, false, "Missing 1", Tone.Danger)]
    [InlineData(0, false, "Matches", Tone.Success)]
    [InlineData(1, false, "Surplus 1", Tone.Warning)]
    [InlineData(-3, true, "-3 resolved", Tone.Neutral)]
    [InlineData(2, true, "+2 resolved", Tone.Neutral)]
    [InlineData(0, true, "Matches", Tone.Success)]
    public void ForVariance_CountedLine_ReturnsBadge(int variance, bool isResolved, string expectedText, Tone expectedTone)
    {
        StatusBadgeModel badge = ReconciliationTone.ForVariance(variance, isResolved);

        Assert.Equal(new StatusBadgeModel(expectedText, expectedTone), badge);
    }

    [Fact]
    public void ForVariance_NotCounted_ReturnsNotCountedWarning()
    {
        StatusBadgeModel badge = ReconciliationTone.ForVariance(null, isResolved: false);

        Assert.Equal(new StatusBadgeModel("Not counted", Tone.Warning), badge);
    }
}
