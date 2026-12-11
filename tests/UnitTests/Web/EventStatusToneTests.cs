using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.UnitTests.Web;

public sealed class EventStatusToneTests
{
    [Theory]
    [InlineData("Planned", "Planned", Tone.Neutral)]
    [InlineData("Applied", "Applied", Tone.Warning)]
    [InlineData("Accepted", "Accepted", Tone.Success)]
    [InlineData("InProgress", "In progress", Tone.Info)]
    [InlineData("Closed", "Closed", Tone.Neutral)]
    [InlineData("Canceled", "Canceled", Tone.Neutral)]
    public void For_KnownStatus_ReturnsMappedBadge(string status, string expectedText, Tone expectedTone)
    {
        StatusBadgeModel badge = EventStatusTone.For(status);

        Assert.Equal(new StatusBadgeModel(expectedText, expectedTone), badge);
    }

    [Theory]
    [InlineData("inprogress", "In progress", Tone.Info)]
    [InlineData("applied", "Applied", Tone.Warning)]
    [InlineData("ACCEPTED", "Accepted", Tone.Success)]
    public void For_DifferentCase_MatchesStatusName(string status, string expectedText, Tone expectedTone)
    {
        StatusBadgeModel badge = EventStatusTone.For(status);

        Assert.Equal(new StatusBadgeModel(expectedText, expectedTone), badge);
    }

    [Fact]
    public void For_UnknownStatus_KeepsRawTextInNeutral()
    {
        StatusBadgeModel badge = EventStatusTone.For("Postponed");

        Assert.Equal(new StatusBadgeModel("Postponed", Tone.Neutral), badge);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void For_MissingStatus_ReturnsUnknownNeutral(string? status)
    {
        StatusBadgeModel badge = EventStatusTone.For(status);

        Assert.Equal(new StatusBadgeModel("Unknown", Tone.Neutral), badge);
    }
}
