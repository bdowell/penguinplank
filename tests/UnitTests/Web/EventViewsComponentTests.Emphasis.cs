using System.Globalization;
using AngleSharp.Dom;
using Bunit;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Pages.Markets;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Status badges and the Upcoming badge on the Event list and details (requirement 5).</summary>
public sealed partial class EventViewsComponentTests
{
    // 09:00 on 11 December 2026 in America/Chicago, the timezone of the test Events.
    private static readonly DateTimeOffset s_now = new(2026, 12, 11, 15, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Planned", "Planned", "text-bg-light")]
    [InlineData("Applied", "Applied", "text-bg-warning")]
    [InlineData("Accepted", "Accepted", "text-bg-success")]
    [InlineData("InProgress", "In progress", "text-bg-info")]
    [InlineData("Closed", "Closed", "text-bg-light")]
    [InlineData("Canceled", "Canceled", "text-bg-light")]
    public async Task EventList_Status_ShowsStatusBadgeAsync(string status, string expectedText, string expectedClass)
    {
        SignIn("Staff");
        _markets.Events = [Event(status: status)];

        IRenderedComponent<EventList> page = _context.Render<EventList>();
        await WaitForTextAsync(page, "Spring Market");

        IElement badge = page.Find("td[data-label='Status'] span.badge");
        Assert.Equal(expectedText, badge.TextContent);
        Assert.Contains(expectedClass, badge.ClassList);
    }

    [Theory]
    [InlineData("Planned", "Planned", "text-bg-light")]
    [InlineData("Applied", "Applied", "text-bg-warning")]
    [InlineData("Accepted", "Accepted", "text-bg-success")]
    [InlineData("InProgress", "In progress", "text-bg-info")]
    [InlineData("Closed", "Closed", "text-bg-light")]
    [InlineData("Canceled", "Canceled", "text-bg-light")]
    public async Task EventDetails_Status_ShowsStatusBadgeInDetailsListAsync(string status, string expectedText, string expectedClass)
    {
        SignIn("Staff");
        _markets.Event = Event(status: status);

        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Venue");

        Assert.Equal("Status", page.Find("#event-summary-heading + dl > dt").TextContent);
        IElement badge = page.Find("#event-summary-heading + dl > dd span.badge");
        Assert.Equal(expectedText, badge.TextContent);
        Assert.Contains(expectedClass, badge.ClassList);
    }

    [Theory]
    [InlineData("2026-12-11T18:00", "Accepted", "Today")]
    [InlineData("2026-12-11T07:00", "InProgress", "Today")]
    [InlineData("2026-12-12T08:00", "Planned", "Tomorrow")]
    [InlineData("2026-12-14T09:00", "Applied", "In 3 days")]
    [InlineData("2026-12-18T23:00", "Accepted", "In 7 days")]
    public async Task EventList_StartsWithinSevenDays_ShowsUpcomingBadgeAsync(string startLocal, string status, string expected)
    {
        SignIn("Staff");
        _markets.Events = [EventStarting(startLocal, status)];

        IRenderedComponent<EventList> page = _context.Render<EventList>();
        await WaitForTextAsync(page, "Spring Market");

        IElement badge = page.Find("th[scope='row'] span.badge");
        Assert.Equal(expected, badge.TextContent);
        Assert.Contains("text-bg-info", badge.ClassList);
        Assert.Contains("ms-1", badge.ClassList);
    }

    [Theory]
    [InlineData("2026-12-19T00:30", "Accepted")]
    [InlineData("2027-01-05T09:00", "Planned")]
    [InlineData("2026-12-10T18:00", "InProgress")]
    [InlineData("2026-12-11T18:00", "Closed")]
    [InlineData("2026-12-11T18:00", "Canceled")]
    public async Task EventList_NotUpcoming_ShowsNoUpcomingBadgeAsync(string startLocal, string status)
    {
        SignIn("Staff");
        _markets.Events = [EventStarting(startLocal, status)];

        IRenderedComponent<EventList> page = _context.Render<EventList>();
        await WaitForTextAsync(page, "Spring Market");

        Assert.Empty(page.FindAll("th[scope='row'] span.badge"));
    }

    [Fact]
    public async Task EventList_UtcDateDiffersFromEventDate_CountsDaysInEventTimezoneAsync()
    {
        // 03:00 UTC on 12 December is still 21:00 on 11 December in Chicago, so a 10:00 start on the 12th is tomorrow.
        _clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 3, 0, 0, TimeSpan.Zero));
        SignIn("Staff");
        _markets.Events = [EventStarting("2026-12-12T10:00", "Accepted")];

        IRenderedComponent<EventList> page = _context.Render<EventList>();
        await WaitForTextAsync(page, "Spring Market");

        Assert.Equal("Tomorrow", page.Find("th[scope='row'] span.badge").TextContent);
    }

    private static EventResponse EventStarting(string startLocal, string status)
    {
        DateTime start = DateTime.ParseExact(startLocal, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
        return Event(status: status) with { Start = start, End = start.AddHours(8) };
    }
}
