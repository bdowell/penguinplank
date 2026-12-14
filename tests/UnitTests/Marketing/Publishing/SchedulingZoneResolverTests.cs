using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="SchedulingZoneResolver"/> (requirement 25).</summary>
public sealed class SchedulingZoneResolverTests
{
    private const string LosAngeles = "America/Los_Angeles";

    [Theory]
    [InlineData(1, 59, 9, 59)]
    [InlineData(3, 0, 10, 0)]
    public void Resolve_SpringForwardTimeOutsideGap_ResolvesWithZoneOffset(int hour, int minute, int utcHour, int utcMinute)
    {
        // 2027-03-14: 01:59 is PST (UTC-8); 03:00 is PDT (UTC-7).
        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(new DateTime(2027, 3, 14, hour, minute, 0), LosAngeles);

        ResolvedSchedule schedule = Assert.IsType<SchedulingZoneResolution.Resolved>(result).Schedule;
        Assert.Equal(new DateTimeOffset(2027, 3, 14, utcHour, utcMinute, 0, TimeSpan.Zero), schedule.Utc);
        Assert.Null(schedule.Occurrence);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 30)]
    public void Resolve_SpringForwardGapTime_RejectsWithNextValidSuggestion(int hour, int minute)
    {
        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(new DateTime(2027, 3, 14, hour, minute, 0), LosAngeles);

        SchedulingZoneResolution.RejectedGap gap = Assert.IsType<SchedulingZoneResolution.RejectedGap>(result);
        Assert.Equal(new DateTime(2027, 3, 14, 3, 0, 0), gap.SuggestedLocalDateTime);
    }

    [Fact]
    public void Resolve_FallBackTimeBeforeOverlap_IsUnambiguous()
    {
        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(new DateTime(2027, 11, 7, 0, 59, 0), LosAngeles);

        ResolvedSchedule schedule = Assert.IsType<SchedulingZoneResolution.Resolved>(result).Schedule;
        Assert.Equal(new DateTimeOffset(2027, 11, 7, 7, 59, 0, TimeSpan.Zero), schedule.Utc);
        Assert.Equal(TimeSpan.FromHours(-7), schedule.Offset);
    }

    [Fact]
    public void Resolve_FallBackTimeAfterOverlap_IsUnambiguous()
    {
        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(new DateTime(2027, 11, 7, 2, 0, 0), LosAngeles);

        ResolvedSchedule schedule = Assert.IsType<SchedulingZoneResolution.Resolved>(result).Schedule;
        Assert.Equal(new DateTimeOffset(2027, 11, 7, 10, 0, 0, TimeSpan.Zero), schedule.Utc);
        Assert.Equal(TimeSpan.FromHours(-8), schedule.Offset);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 30)]
    public void Resolve_FallBackOverlapWithoutChoice_NeedsChoiceWithBothInstantsAndFirstDefault(int hour, int minute)
    {
        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(new DateTime(2027, 11, 7, hour, minute, 0), LosAngeles);

        SchedulingZoneResolution.NeedsOccurrenceChoice choice = Assert.IsType<SchedulingZoneResolution.NeedsOccurrenceChoice>(result);
        Assert.Equal(new DateTimeOffset(2027, 11, 7, 8 + (hour - 1), minute, 0, TimeSpan.Zero), choice.FirstUtc);
        Assert.Equal(new DateTimeOffset(2027, 11, 7, 9 + (hour - 1), minute, 0, TimeSpan.Zero), choice.SecondUtc);
        Assert.Equal(AmbiguousOccurrence.First, choice.DefaultChoice);
    }

    [Theory]
    [InlineData(AmbiguousOccurrence.First, 8, -7)]
    [InlineData(AmbiguousOccurrence.Second, 9, -8)]
    public void Resolve_FallBackOverlapWithChoice_UsesChosenOccurrence(AmbiguousOccurrence occurrence, int utcHour, int offsetHours)
    {
        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(new DateTime(2027, 11, 7, 1, 30, 0), LosAngeles, occurrence);

        ResolvedSchedule schedule = Assert.IsType<SchedulingZoneResolution.Resolved>(result).Schedule;
        Assert.Equal(new DateTimeOffset(2027, 11, 7, utcHour, 30, 0, TimeSpan.Zero), schedule.Utc);
        Assert.Equal(TimeSpan.FromHours(offsetHours), schedule.Offset);
        Assert.Equal(occurrence, schedule.Occurrence);
    }

    [Fact]
    public void Resolve_Resolved_CarriesLocalValueAndZoneId()
    {
        var local = new DateTime(2027, 6, 5, 9, 15, 0);

        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(local, LosAngeles);

        ResolvedSchedule schedule = Assert.IsType<SchedulingZoneResolution.Resolved>(result).Schedule;
        Assert.Equal(local, schedule.LocalDateTime);
        Assert.Equal(LosAngeles, schedule.ZoneId);
        Assert.Equal(new DateTimeOffset(2027, 6, 5, 16, 15, 0, TimeSpan.Zero), schedule.Utc);
    }

    [Fact]
    public void Resolve_ChoiceGivenForUnambiguousTime_IgnoresChoice()
    {
        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(new DateTime(2027, 6, 5, 9, 0, 0), LosAngeles, AmbiguousOccurrence.Second);

        ResolvedSchedule schedule = Assert.IsType<SchedulingZoneResolution.Resolved>(result).Schedule;
        Assert.Null(schedule.Occurrence);
        Assert.Equal(TimeSpan.FromHours(-7), schedule.Offset);
    }

    [Fact]
    public void Resolve_NonDstZone_ResolvesWithoutGapOrOverlap()
    {
        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(new DateTime(2027, 3, 14, 2, 30, 0), "UTC");

        ResolvedSchedule schedule = Assert.IsType<SchedulingZoneResolution.Resolved>(result).Schedule;
        Assert.Equal(new DateTimeOffset(2027, 3, 14, 2, 30, 0, TimeSpan.Zero), schedule.Utc);
        Assert.Equal(TimeSpan.Zero, schedule.Offset);
    }

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Resolve_AnyDateTimeKind_IsIgnored(DateTimeKind kind)
    {
        var local = new DateTime(2027, 6, 5, 9, 0, 0, kind);

        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(local, LosAngeles);

        ResolvedSchedule schedule = Assert.IsType<SchedulingZoneResolution.Resolved>(result).Schedule;
        Assert.Equal(new DateTimeOffset(2027, 6, 5, 16, 0, 0, TimeSpan.Zero), schedule.Utc);
        Assert.Equal(DateTimeKind.Unspecified, schedule.LocalDateTime.Kind);
    }

    [Theory]
    [InlineData("Not/AZone")]
    [InlineData("Nowhere")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Resolve_UnknownOrEmptyZone_ReturnsInvalidZone(string? zoneId)
    {
        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(new DateTime(2027, 6, 5, 9, 0, 0), zoneId);

        SchedulingZoneResolution.InvalidZone invalid = Assert.IsType<SchedulingZoneResolution.InvalidZone>(result);
        Assert.Equal(zoneId, invalid.ZoneId);
    }

    [Theory]
    [InlineData("Pacific Standard Time")]
    [InlineData("Eastern Standard Time")]
    public void Resolve_WindowsStyleZoneId_ReturnsInvalidZone(string zoneId)
    {
        SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(new DateTime(2027, 6, 5, 9, 0, 0), zoneId);

        Assert.IsType<SchedulingZoneResolution.InvalidZone>(result);
    }
}
