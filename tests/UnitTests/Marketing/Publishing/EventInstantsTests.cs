using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="EventInstants.FromLocal"/> and <see cref="EventLocalTime"/>.</summary>
public sealed class EventInstantsTests
{
    private static readonly TimeZoneInfo s_losAngeles = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");

    [Fact]
    public void FromLocal_EndGiven_ConvertsBothTimesInZone()
    {
        EventInstants instants = EventInstants.FromLocal(
            new DateTime(2027, 6, 5, 9, 0, 0),
            new DateTime(2027, 6, 5, 16, 0, 0),
            s_losAngeles);

        Assert.Equal(new DateTimeOffset(2027, 6, 5, 16, 0, 0, TimeSpan.Zero), instants.StartUtc);
        Assert.Equal(new DateTimeOffset(2027, 6, 5, 23, 0, 0, TimeSpan.Zero), instants.EndBoundaryUtc);
    }

    [Fact]
    public void FromLocal_NoEndOnOrdinaryDay_EndBoundaryIsNextLocalMidnight()
    {
        EventInstants instants = EventInstants.FromLocal(new DateTime(2027, 6, 5, 9, 0, 0), null, s_losAngeles);

        // 2027-06-06 00:00 PDT (UTC-7).
        Assert.Equal(new DateTimeOffset(2027, 6, 6, 7, 0, 0, TimeSpan.Zero), instants.EndBoundaryUtc);
    }

    [Fact]
    public void FromLocal_NoEndOnSpringForwardDay_EndBoundaryIsNextLocalMidnightInDaylightTime()
    {
        // 2027-03-14 starts in PST (UTC-8) and clocks jump at 02:00; the following midnight is in PDT (UTC-7).
        EventInstants instants = EventInstants.FromLocal(new DateTime(2027, 3, 14, 0, 30, 0), null, s_losAngeles);

        Assert.Equal(new DateTimeOffset(2027, 3, 14, 8, 30, 0, TimeSpan.Zero), instants.StartUtc);
        Assert.Equal(new DateTimeOffset(2027, 3, 15, 7, 0, 0, TimeSpan.Zero), instants.EndBoundaryUtc);
        Assert.Equal(TimeSpan.FromHours(22.5), instants.EndBoundaryUtc - instants.StartUtc);
    }

    [Fact]
    public void FromLocal_NoEndOnFallBackDay_EndBoundaryIsNextLocalMidnightInStandardTime()
    {
        // 2027-11-07 starts in PDT (UTC-7) and clocks fall back at 02:00; the following midnight is in PST (UTC-8).
        EventInstants instants = EventInstants.FromLocal(new DateTime(2027, 11, 7, 0, 30, 0), null, s_losAngeles);

        Assert.Equal(new DateTimeOffset(2027, 11, 7, 7, 30, 0, TimeSpan.Zero), instants.StartUtc);
        Assert.Equal(new DateTimeOffset(2027, 11, 8, 8, 0, 0, TimeSpan.Zero), instants.EndBoundaryUtc);
        Assert.Equal(TimeSpan.FromHours(24.5), instants.EndBoundaryUtc - instants.StartUtc);
    }

    [Fact]
    public void FromLocal_NoEndStartingLateEvening_EndBoundaryIsSameNightMidnight()
    {
        EventInstants instants = EventInstants.FromLocal(new DateTime(2027, 6, 5, 23, 59, 59), null, s_losAngeles);

        Assert.Equal(TimeSpan.FromSeconds(1), instants.EndBoundaryUtc - instants.StartUtc);
    }

    [Fact]
    public void FromLocal_EndNotAfterStart_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => EventInstants.FromLocal(
            new DateTime(2027, 6, 5, 9, 0, 0),
            new DateTime(2027, 6, 5, 9, 0, 0),
            s_losAngeles));
    }

    [Fact]
    public void ToUtc_SkippedSpringForwardTime_MovesForwardOneHour()
    {
        // 02:30 does not exist on 2027-03-14 in Los Angeles; it becomes 03:30 PDT.
        DateTimeOffset utc = EventLocalTime.ToUtc(new DateTime(2027, 3, 14, 2, 30, 0), s_losAngeles);

        Assert.Equal(new DateTimeOffset(2027, 3, 14, 10, 30, 0, TimeSpan.Zero), utc);
    }

    [Fact]
    public void ToUtc_RepeatedFallBackTime_UsesFirstOccurrence()
    {
        // 01:30 occurs twice on 2027-11-07 in Los Angeles; the first is 01:30 PDT.
        DateTimeOffset utc = EventLocalTime.ToUtc(new DateTime(2027, 11, 7, 1, 30, 0), s_losAngeles);

        Assert.Equal(new DateTimeOffset(2027, 11, 7, 8, 30, 0, TimeSpan.Zero), utc);
    }

    [Fact]
    public void ToUtc_UtcKindInput_KindIgnored()
    {
        DateTimeOffset utc = EventLocalTime.ToUtc(new DateTime(2027, 6, 5, 9, 0, 0, DateTimeKind.Utc), s_losAngeles);

        Assert.Equal(new DateTimeOffset(2027, 6, 5, 16, 0, 0, TimeSpan.Zero), utc);
    }
}
