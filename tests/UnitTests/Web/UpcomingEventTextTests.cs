using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.UnitTests.Web;

public sealed class UpcomingEventTextTests
{
    private const string LosAngeles = "America/Los_Angeles";

    private static readonly DateTimeOffset s_now = new(2026, 12, 11, 15, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, "Today")]
    [InlineData(1, "Tomorrow")]
    [InlineData(2, "In 2 days")]
    [InlineData(7, "In 7 days")]
    public void For_WithinWindow_ReturnsDayText(int daysAhead, string expected)
    {
        string? text = UpcomingEventText.For(s_now.AddDays(daysAhead), "UTC", "Accepted", s_now);

        Assert.Equal(expected, text);
    }

    [Fact]
    public void For_EarlierSameDay_ReturnsToday()
    {
        string? text = UpcomingEventText.For(s_now.AddHours(-3), "UTC", "InProgress", s_now);

        Assert.Equal("Today", text);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(-1)]
    public void For_OutsideWindow_ReturnsNull(int daysAhead)
    {
        string? text = UpcomingEventText.For(s_now.AddDays(daysAhead), "UTC", "Planned", s_now);

        Assert.Null(text);
    }

    [Theory]
    [InlineData("Closed")]
    [InlineData("Canceled")]
    [InlineData("canceled")]
    public void For_FinalStatus_ReturnsNull(string status)
    {
        string? text = UpcomingEventText.For(s_now.AddDays(1), "UTC", status, s_now);

        Assert.Null(text);
    }

    [Fact]
    public void For_LocalDateDiffersFromUtcDate_CountsLocalDates()
    {
        // 06:00Z on Dec 11 is still Dec 10 in Los Angeles; 18:00Z on Dec 11 is Dec 11 there.
        DateTimeOffset now = new(2026, 12, 11, 6, 0, 0, TimeSpan.Zero);
        DateTimeOffset start = new(2026, 12, 11, 18, 0, 0, TimeSpan.Zero);

        string? text = UpcomingEventText.For(start, LosAngeles, "Accepted", now);

        Assert.Equal("Tomorrow", text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Not/A_Zone")]
    public void For_MissingOrUnknownTimezone_FallsBackToUtc(string? timezone)
    {
        DateTimeOffset now = new(2026, 12, 11, 6, 0, 0, TimeSpan.Zero);
        DateTimeOffset start = new(2026, 12, 11, 18, 0, 0, TimeSpan.Zero);

        string? text = UpcomingEventText.For(start, timezone, "Accepted", now);

        Assert.Equal("Today", text);
    }
}
