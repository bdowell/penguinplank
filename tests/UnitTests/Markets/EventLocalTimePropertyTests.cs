using CsCheck;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Property 28 (requirement 6.5): an Event's local wall-clock time, converted to its stored instant in the Event's
/// own IANA zone and back, yields the original wall-clock time, including on either side of a daylight-saving
/// transition. A wall-clock time that falls inside a spring-forward gap does not exist, so it resolves to the first
/// valid minute after the gap (the documented rule of <see cref="LocalDateConverter.ToStoredInstant"/>).
/// </summary>
public class EventLocalTimePropertyTests
{
    private const int Iterations = 1000;
    private const int FirstYear = 2020;
    private const int LastYear = 2035;

    private static readonly string[] s_zoneIds =
    [
        "America/New_York",
        "Europe/London",
        "America/Los_Angeles",
        "Australia/Sydney",
    ];

    private static readonly Gen<TimeZoneInfo> s_genZone =
        Gen.OneOfConst([.. s_zoneIds.Select(TimeZoneInfo.FindSystemTimeZoneById)]);

    private static readonly Gen<DateTime> s_genAnyLocalTime =
        Gen.Select(
            Gen.Int[new DateOnly(FirstYear, 1, 1).DayNumber, new DateOnly(LastYear, 12, 31).DayNumber],
            Gen.Int[0, (24 * 60) - 1],
            (dayNumber, minuteOfDay) =>
                DateOnly.FromDayNumber(dayNumber).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified).AddMinutes(minuteOfDay));

    // Transition dates of each zone, found by comparing the offset at the start of consecutive days.
    private static readonly (TimeZoneInfo Zone, DateOnly[] Dates)[] s_zonesWithTransitions =
    [
        .. s_zoneIds.Select(zoneId =>
        {
            TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
            return (zone, FindTransitionDates(zone));
        }),
    ];

    private static readonly Gen<(TimeZoneInfo Zone, DateTime LocalTime)> s_genNearTransition =
        Gen.OneOfConst(s_zonesWithTransitions).SelectMany(entry =>
            Gen.OneOfConst(entry.Dates)
                .SelectMany(date => Gen.Int[-180, 420].Select(minuteShift =>
                    (entry.Zone, date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified).AddMinutes(minuteShift)))));

    // Concentrated on the early-morning hours where every sampled zone has its spring-forward gap.
    private static readonly Gen<(TimeZoneInfo Zone, DateTime LocalTime)> s_genGapCandidate =
        Gen.OneOfConst(s_zonesWithTransitions).SelectMany(entry =>
            Gen.OneOfConst(entry.Dates)
                .SelectMany(date => Gen.Int[60, 240].Select(minuteShift =>
                    (entry.Zone, date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified).AddMinutes(minuteShift)))));

    private static readonly Gen<(TimeZoneInfo Zone, DateTime LocalTime)> s_genZoneAndLocalTime = Gen.Frequency(
        (1, Gen.Select(s_genZone, s_genAnyLocalTime, (zone, local) => (zone, local))),
        (3, s_genNearTransition));

    [Fact]
    public void ToLocalDateTime_StoredInstantOfAnyExistingLocalTime_ReturnsTheOriginalWallClock()
    {
        s_genZoneAndLocalTime.Where(sample => !sample.Zone.IsInvalidTime(sample.LocalTime)).Sample(
            sample =>
            {
                (TimeZoneInfo zone, DateTime local) = sample;

                DateTimeOffset stored = LocalDateConverter.ToStoredInstant(local, zone);

                return LocalDateConverter.ToLocalDateTime(stored, zone) == local
                    && stored.Offset == zone.GetUtcOffset(local);
            },
            iter: Iterations);
    }

    [Fact]
    public void ToLocalDateTime_StoredInstantReExpressedInUtc_ReturnsTheOriginalWallClock()
    {
        s_genZoneAndLocalTime.Where(sample => !sample.Zone.IsInvalidTime(sample.LocalTime)).Sample(
            sample =>
            {
                (TimeZoneInfo zone, DateTime local) = sample;
                DateTimeOffset stored = LocalDateConverter.ToStoredInstant(local, zone);

                DateTimeOffset asUtc = stored.ToUniversalTime();

                return LocalDateConverter.ToLocalDateTime(asUtc, zone) == local;
            },
            iter: Iterations);
    }

    [Fact]
    public void ToStoredInstant_LocalTimeInsideASpringForwardGap_ResolvesToTheFirstValidMinuteAfterIt()
    {
        int gapsChecked = 0;
        s_genGapCandidate.Sample(
            sample =>
            {
                (TimeZoneInfo zone, DateTime local) = sample;
                if (!zone.IsInvalidTime(local))
                {
                    return true;
                }

                gapsChecked++;
                DateTimeOffset stored = LocalDateConverter.ToStoredInstant(local, zone);
                DateTime resolved = LocalDateConverter.ToLocalDateTime(stored, zone);

                return !zone.IsInvalidTime(resolved)
                    && resolved > local
                    && zone.IsInvalidTime(resolved.AddMinutes(-1))
                    && LocalDateConverter.ToStoredInstant(resolved, zone) == stored;
            },
            iter: Iterations);
        Assert.True(gapsChecked > 0);
    }

    [Fact]
    public void Resolve_AnyExistingLocalStartAndEnd_StoresInstantsThatReadBackAsTheEnteredLocalTimes()
    {
        s_genZoneAndLocalTime.Where(sample => !sample.Zone.IsInvalidTime(sample.LocalTime)
                && !sample.Zone.IsInvalidTime(sample.LocalTime.AddHours(6))).Sample(
            sample =>
            {
                (TimeZoneInfo zone, DateTime start) = sample;
                DateTime end = start.AddHours(6);
                var draft = new EventDetailsDraft(
                    "Night Market", "Pier 39", null, zone.Id, start, end, null, null, null, null, null, null, null, null);

                Result<EventDetails> result = EventDetailsPolicy.Resolve(draft);

                return result.IsSuccess
                    && LocalDateConverter.ToLocalDateTime(result.Value.Start, zone) == start
                    && LocalDateConverter.ToLocalDateTime(result.Value.End, zone) == end;
            },
            iter: Iterations);
    }

    private static DateOnly[] FindTransitionDates(TimeZoneInfo zone)
    {
        var dates = new List<DateOnly>();
        DateTime day = new(FirstYear, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        DateTime last = new(LastYear, 12, 31, 0, 0, 0, DateTimeKind.Unspecified);
        TimeSpan previous = zone.GetUtcOffset(DateTime.SpecifyKind(day, DateTimeKind.Utc));
        for (; day <= last; day = day.AddDays(1))
        {
            TimeSpan offset = zone.GetUtcOffset(DateTime.SpecifyKind(day.AddDays(1), DateTimeKind.Utc));
            if (offset != previous)
            {
                dates.Add(DateOnly.FromDateTime(day));
            }

            previous = offset;
        }

        return [.. dates];
    }
}
