using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="StaleContentPolicy"/>.</summary>
public sealed class StaleContentPolicyTests
{
    private static readonly TimeSpan s_second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_window = TimeSpan.FromHours(24);
    private static readonly DateTimeOffset s_start = new(2027, 6, 5, 16, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_end = new(2027, 6, 5, 23, 0, 0, TimeSpan.Zero);
    private static readonly EventInstants s_instants = new(s_start, s_end);

    [Theory]
    [InlineData(StaleCheckPoint.PublishCall, -1, null)]
    [InlineData(StaleCheckPoint.PublishCall, 0, StaleRule.AnnouncementEventStarted)]
    [InlineData(StaleCheckPoint.PublishCall, 1, StaleRule.AnnouncementEventStarted)]
    [InlineData(StaleCheckPoint.ContainerCreation, -1, null)]
    [InlineData(StaleCheckPoint.ContainerCreation, 0, StaleRule.AnnouncementEventStarted)]
    [InlineData(StaleCheckPoint.ContainerCreation, 1, StaleRule.AnnouncementEventStarted)]
    public void Evaluate_AnnouncementAroundStart_StaleFromStartInclusive(StaleCheckPoint checkPoint, int offsetSeconds, StaleRule? expected)
    {
        AssertRule(expected, Evaluate(PostIntent.Announcement, s_start + (s_second * offsetSeconds), checkPoint));
    }

    [Theory]
    [InlineData(-1, StaleRule.HappeningNowNotStarted)]
    [InlineData(0, null)]
    [InlineData(1, null)]
    public void Evaluate_HappeningNowPublishCallAroundStart_FreshFromStartInclusive(int offsetSeconds, StaleRule? expected)
    {
        AssertRule(expected, Evaluate(PostIntent.HappeningNow, s_start + (s_second * offsetSeconds), StaleCheckPoint.PublishCall));
    }

    [Theory]
    [InlineData(StaleCheckPoint.PublishCall, -1, null)]
    [InlineData(StaleCheckPoint.PublishCall, 0, StaleRule.HappeningNowEventEnded)]
    [InlineData(StaleCheckPoint.PublishCall, 1, StaleRule.HappeningNowEventEnded)]
    [InlineData(StaleCheckPoint.ContainerCreation, -1, null)]
    [InlineData(StaleCheckPoint.ContainerCreation, 0, StaleRule.HappeningNowEventEnded)]
    [InlineData(StaleCheckPoint.ContainerCreation, 1, StaleRule.HappeningNowEventEnded)]
    public void Evaluate_HappeningNowAroundEndBoundary_StaleAtEndBoundaryExclusive(StaleCheckPoint checkPoint, int offsetSeconds, StaleRule? expected)
    {
        AssertRule(expected, Evaluate(PostIntent.HappeningNow, s_end + (s_second * offsetSeconds), checkPoint));
    }

    [Theory]
    [InlineData(-1, StaleRule.RecapEventNotEnded)]
    [InlineData(0, null)]
    [InlineData(1, null)]
    public void Evaluate_RecapPublishCallAroundEndBoundary_FreshFromEndBoundaryInclusive(int offsetSeconds, StaleRule? expected)
    {
        AssertRule(expected, Evaluate(PostIntent.Recap, s_end + (s_second * offsetSeconds), StaleCheckPoint.PublishCall));
    }

    [Fact]
    public void Evaluate_HappeningNowWhileEventActive_Fresh()
    {
        DateTimeOffset midEvent = s_start.AddHours(3);

        AssertRule(null, Evaluate(PostIntent.HappeningNow, midEvent, StaleCheckPoint.PublishCall));
        AssertRule(null, Evaluate(PostIntent.HappeningNow, midEvent, StaleCheckPoint.ContainerCreation));
    }

    [Fact]
    public void Evaluate_HappeningNowContainerBeforeStart_NotBlocked()
    {
        // A post planned exactly at the start has its container prepared up to the lead window earlier.
        DateTimeOffset containerTime = s_start - TimeSpan.FromMinutes(30);

        AssertRule(null, Evaluate(PostIntent.HappeningNow, containerTime, StaleCheckPoint.ContainerCreation));
    }

    [Fact]
    public void Evaluate_RecapContainerBeforeEndBoundary_NotBlocked()
    {
        AssertRule(null, Evaluate(PostIntent.Recap, s_end - TimeSpan.FromMinutes(30), StaleCheckPoint.ContainerCreation));
    }

    [Fact]
    public void Evaluate_RecapYearsAfterEndBoundary_NeverStaleBecauseOfEventTimes()
    {
        AssertRule(null, Evaluate(PostIntent.Recap, s_end.AddYears(5), StaleCheckPoint.PublishCall));
    }

    [Fact]
    public void Evaluate_HappeningNowApprovedDaysAhead_PlannedTimeInsideWindowAndPublishFresh()
    {
        DateTimeOffset approvedAt = s_start.AddDays(-5);
        DateTimeOffset planned = s_start.AddHours(1);

        Assert.True(IntentWindow.Contains(PostIntent.HappeningNow, s_instants, planned));
        AssertRule(StaleRule.HappeningNowNotStarted, Evaluate(PostIntent.HappeningNow, approvedAt, StaleCheckPoint.PublishCall));
        AssertRule(null, Evaluate(PostIntent.HappeningNow, planned, StaleCheckPoint.PublishCall));
    }

    [Fact]
    public void Evaluate_EventWithoutEnd_UsesNextLocalMidnightBoundary()
    {
        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        EventInstants instants = EventInstants.FromLocal(new DateTime(2027, 6, 5, 9, 0, 0), null, zone);
        DateTimeOffset midnight = new(2027, 6, 6, 7, 0, 0, TimeSpan.Zero);
        StaleContentInput happeningNow = new(PostIntent.HappeningNow, null);
        StaleContentInput recap = new(PostIntent.Recap, null);

        AssertRule(null, StaleContentPolicy.Evaluate(happeningNow, instants, midnight - s_second, s_window, StaleCheckPoint.PublishCall));
        AssertRule(StaleRule.HappeningNowEventEnded, StaleContentPolicy.Evaluate(happeningNow, instants, midnight, s_window, StaleCheckPoint.PublishCall));
        AssertRule(StaleRule.RecapEventNotEnded, StaleContentPolicy.Evaluate(recap, instants, midnight - s_second, s_window, StaleCheckPoint.PublishCall));
        AssertRule(null, StaleContentPolicy.Evaluate(recap, instants, midnight, s_window, StaleCheckPoint.PublishCall));
    }

    [Fact]
    public void Evaluate_NoIntentLongAfterEvent_NeverStaleBecauseOfEventTimes()
    {
        StaleContentInput snapshot = new(null, null);

        AssertRule(null, StaleContentPolicy.Evaluate(snapshot, s_instants, s_end.AddDays(30), s_window, StaleCheckPoint.PublishCall));
    }

    [Theory]
    [InlineData(-1, null)]
    [InlineData(0, null)]
    [InlineData(1, StaleRule.AvailabilityAged)]
    public void Evaluate_RestockAvailabilityAroundWindow_StaleOnlyBeyondWindow(int offsetSeconds, StaleRule? expected)
    {
        DateTimeOffset capturedAt = new(2027, 6, 1, 12, 0, 0, TimeSpan.Zero);
        StaleContentInput restock = new(null, capturedAt);
        DateTimeOffset now = capturedAt + s_window + (s_second * offsetSeconds);

        AssertRule(expected, StaleContentPolicy.Evaluate(restock, null, now, s_window, StaleCheckPoint.PublishCall));
        AssertRule(expected, StaleContentPolicy.Evaluate(restock, null, now, s_window, StaleCheckPoint.ContainerCreation));
    }

    [Fact]
    public void Evaluate_RestockWithoutAvailability_Fresh()
    {
        StaleContentInput restock = new(null, null);

        AssertRule(null, StaleContentPolicy.Evaluate(restock, null, s_end.AddYears(1), s_window, StaleCheckPoint.PublishCall));
    }

    [Fact]
    public void Evaluate_EventPostWithAgedAvailability_StaleOnAvailability()
    {
        StaleContentInput snapshot = new(PostIntent.HappeningNow, s_start.AddDays(-2));

        AssertRule(StaleRule.AvailabilityAged, StaleContentPolicy.Evaluate(snapshot, s_instants, s_start.AddHours(1), s_window, StaleCheckPoint.PublishCall));
    }

    [Theory]
    [InlineData(PostIntent.Announcement, StaleCheckPoint.ContainerCreation)]
    [InlineData(PostIntent.Announcement, StaleCheckPoint.PublishCall)]
    [InlineData(PostIntent.HappeningNow, StaleCheckPoint.ContainerCreation)]
    [InlineData(PostIntent.HappeningNow, StaleCheckPoint.PublishCall)]
    [InlineData(PostIntent.Recap, StaleCheckPoint.ContainerCreation)]
    [InlineData(PostIntent.Recap, StaleCheckPoint.PublishCall)]
    public void Evaluate_EventIntentWithoutEventTimes_FailsClosedAtAnyInstant(PostIntent intent, StaleCheckPoint checkPoint)
    {
        StaleContentInput snapshot = new(intent, null);
        DateTimeOffset[] instantsToTry =
        [
            s_start - s_second,
            s_start,
            s_end - s_second,
            s_end,
            s_end.AddYears(5),
        ];

        foreach (DateTimeOffset now in instantsToTry)
        {
            AssertRule(StaleRule.EventTimesUnavailable, StaleContentPolicy.Evaluate(snapshot, null, now, s_window, checkPoint));
        }
    }



    [Fact]
    public void Evaluate_EventIntentWithoutEventTimesAndAgedAvailability_ReportsMissingTimesFirst()
    {
        StaleContentInput snapshot = new(PostIntent.HappeningNow, s_start.AddDays(-30));

        AssertRule(StaleRule.EventTimesUnavailable, StaleContentPolicy.Evaluate(snapshot, null, s_start, s_window, StaleCheckPoint.PublishCall));
    }

    [Fact]
    public void Evaluate_EventIntentWithEventTimes_StillUsesTheBoundaryRules()
    {
        // The fail-closed branch must not change behaviour when the times are present.
        AssertRule(null, Evaluate(PostIntent.Announcement, s_start - s_second, StaleCheckPoint.PublishCall));
        AssertRule(StaleRule.AnnouncementEventStarted, Evaluate(PostIntent.Announcement, s_start, StaleCheckPoint.PublishCall));
        AssertRule(null, Evaluate(PostIntent.HappeningNow, s_end - s_second, StaleCheckPoint.PublishCall));
        AssertRule(StaleRule.HappeningNowEventEnded, Evaluate(PostIntent.HappeningNow, s_end, StaleCheckPoint.PublishCall));
        AssertRule(StaleRule.RecapEventNotEnded, Evaluate(PostIntent.Recap, s_end - s_second, StaleCheckPoint.PublishCall));
        AssertRule(null, Evaluate(PostIntent.Recap, s_end, StaleCheckPoint.PublishCall));
    }

    [Theory]
    [InlineData(StaleCheckPoint.ContainerCreation)]
    [InlineData(StaleCheckPoint.PublishCall)]
    public void Evaluate_NonEventPostWithoutEventTimes_FreshAtAnyInstant(StaleCheckPoint checkPoint)
    {
        StaleContentInput snapshot = new(null, null);

        AssertRule(null, StaleContentPolicy.Evaluate(snapshot, null, s_start, s_window, checkPoint));
        AssertRule(null, StaleContentPolicy.Evaluate(snapshot, null, s_end.AddYears(5), s_window, checkPoint));
    }

    [Fact]
    public void StaleRule_Members_KeepTheirPinnedNumericValues()
    {
        Assert.Equal(0, (int)StaleRule.AnnouncementEventStarted);
        Assert.Equal(1, (int)StaleRule.HappeningNowEventEnded);
        Assert.Equal(2, (int)StaleRule.AvailabilityAged);
        Assert.Equal(3, (int)StaleRule.HappeningNowNotStarted);
        Assert.Equal(4, (int)StaleRule.RecapEventNotEnded);
        Assert.Equal(5, (int)StaleRule.EventTimesUnavailable);
    }

    [Fact]
    public void Evaluate_NegativeWindow_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => StaleContentPolicy.Evaluate(
            new StaleContentInput(null, null), null, s_start, TimeSpan.FromSeconds(-1), StaleCheckPoint.PublishCall));
    }

    private static StaleContentResult Evaluate(PostIntent intent, DateTimeOffset now, StaleCheckPoint checkPoint)
    {
        return StaleContentPolicy.Evaluate(new StaleContentInput(intent, null), s_instants, now, s_window, checkPoint);
    }

    private static void AssertRule(StaleRule? expected, StaleContentResult result)
    {
        Assert.Equal(expected is not null, result.IsStale);
        Assert.Equal(expected, result.Rule);
    }
}
