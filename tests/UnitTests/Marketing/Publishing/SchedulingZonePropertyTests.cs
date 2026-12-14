using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 33: Scheduling zone resolves DST consistently**
/// <para>
/// For any local date and time in the Scheduling_Zone that is not in a spring-forward gap, resolving it to UTC and back
/// to local through the stored zone id returns the same local value. A local time inside a spring-forward gap is always
/// rejected and never shifted. A local time inside a fall-back overlap needs an occurrence choice unless one is given
/// (the pre-selected default is First); the first and second occurrence resolve to distinct UTC instants, the first being
/// the earlier one. <see cref="TimeZoneInfo"/> for America/Los_Angeles is the independent oracle.
/// </para>
/// Validates: Requirements 25.1, 25.2, 25.3, 25.4, 25.5
/// </summary>
public sealed class SchedulingZonePropertyTests
{
    private const int Iterations = 1000;
    private const int MinutesPerDay = 24 * 60;
    private const int MaximumNormalizeMinutes = 4 * 60;
    private const string ZoneId = SchedulingZoneResolver.DefaultZoneId;

    private static readonly DateTime s_rangeStart = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
    private static readonly DateTime s_springForwardDay = new(2027, 3, 14, 0, 0, 0, DateTimeKind.Unspecified);
    private static readonly DateTime s_fallBackDay = new(2027, 11, 7, 0, 0, 0, DateTimeKind.Unspecified);

    // Minute-granularity local times: several years of ordinary times, whole transition days and the hours around the changes.
    private static readonly Gen<DateTime> s_genLocal = Gen.Frequency(
        (4, Gen.Int[0, 5 * 366 * MinutesPerDay].Select(minutes => s_rangeStart.AddMinutes(minutes))),
        (2, Gen.Int[0, MinutesPerDay - 1].Select(minutes => s_springForwardDay.AddMinutes(minutes))),
        (2, Gen.Int[0, MinutesPerDay - 1].Select(minutes => s_fallBackDay.AddMinutes(minutes))),
        (2, Gen.Int[60, 180].Select(minutes => s_springForwardDay.AddMinutes(minutes))),
        (2, Gen.Int[0, 180].Select(minutes => s_fallBackDay.AddMinutes(minutes))));

    private static readonly Gen<AmbiguousOccurrence> s_genOccurrence = Gen.OneOfConst(
        AmbiguousOccurrence.First,
        AmbiguousOccurrence.Second);

    private static readonly Gen<AmbiguousOccurrence?> s_genOptionalOccurrence = Gen.Frequency(
        (1, Gen.Bool.Select(_ => (AmbiguousOccurrence?)null)),
        (2, s_genOccurrence.Select(occurrence => (AmbiguousOccurrence?)occurrence)));

    private static readonly Gen<DateTimeKind> s_genKind = Gen.OneOfConst(
        DateTimeKind.Unspecified,
        DateTimeKind.Utc,
        DateTimeKind.Local);

    private static TimeZoneInfo Zone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(ZoneId);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new InvalidOperationException(
                $"The oracle time zone '{ZoneId}' is not available on this host; the scheduling-zone property tests cannot run.",
                exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new InvalidOperationException(
                $"The oracle time zone '{ZoneId}' is corrupt on this host; the scheduling-zone property tests cannot run.",
                exception);
        }
    }

    private static DateTimeOffset UtcOf(DateTime local, TimeSpan offset) => new(local.Ticks - offset.Ticks, TimeSpan.Zero);

    // Standard offset of the zone, and the daylight offset one hour later.
    private static TimeSpan StandardOffset(TimeZoneInfo zone) => zone.BaseUtcOffset;

    private static TimeSpan DaylightOffset(TimeZoneInfo zone) => zone.BaseUtcOffset + TimeSpan.FromHours(1);

    private static bool IsUnambiguousValid(TimeZoneInfo zone, DateTime local)
    {
        return !zone.IsInvalidTime(local) && !zone.IsAmbiguousTime(local);
    }

    // Moves forward minute by minute to the next local time that is neither skipped nor repeated.
    private static DateTime NextUnambiguousValid(TimeZoneInfo zone, DateTime local)
    {
        DateTime candidate = local;
        for (int step = 0; step < MaximumNormalizeMinutes && !IsUnambiguousValid(zone, candidate); step++)
        {
            candidate = candidate.AddMinutes(1);
        }

        return candidate;
    }

    [Fact]
    public void Resolve_OracleCoversBothTransitionDays_ProducesGapAndOverlapTimes()
    {
        TimeZoneInfo zone = Zone();

        bool hasGap = Enumerable.Range(0, MinutesPerDay).Any(m => zone.IsInvalidTime(s_springForwardDay.AddMinutes(m)));
        bool hasOverlap = Enumerable.Range(0, MinutesPerDay).Any(m => zone.IsAmbiguousTime(s_fallBackDay.AddMinutes(m)));

        Assert.True(hasGap, "Expected a spring-forward gap on 2027-03-14.");
        Assert.True(hasOverlap, "Expected a fall-back overlap on 2027-11-07.");
    }

    [Fact]
    public void Resolve_LocalTimeInGap_IsAlwaysRejectedAndNeverShifted()
    {
        TimeZoneInfo zone = Zone();
        Gen.Select(s_genLocal, s_genOptionalOccurrence).Sample(
            sample =>
            {
                (DateTime local, AmbiguousOccurrence? occurrence) = sample;
                if (!zone.IsInvalidTime(local))
                {
                    return true;
                }

                SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(local, ZoneId, occurrence);

                return result is SchedulingZoneResolution.RejectedGap gap
                    && gap.SuggestedLocalDateTime > local
                    && !zone.IsInvalidTime(gap.SuggestedLocalDateTime);
            },
            iter: Iterations);
    }

    [Fact]
    public void Resolve_LocalTimeInOverlapWithoutChoice_NeedsChoiceDefaultingToFirstWithEarlierUtc()
    {
        TimeZoneInfo zone = Zone();
        s_genLocal.Sample(
            local =>
            {
                if (!zone.IsAmbiguousTime(local))
                {
                    return true;
                }

                SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(local, ZoneId);

                return result is SchedulingZoneResolution.NeedsOccurrenceChoice choice
                    && choice.DefaultChoice == AmbiguousOccurrence.First
                    && choice.FirstUtc == UtcOf(local, DaylightOffset(zone))
                    && choice.SecondUtc == UtcOf(local, StandardOffset(zone))
                    && choice.FirstUtc < choice.SecondUtc;
            },
            iter: Iterations);
    }

    [Fact]
    public void Resolve_LocalTimeInOverlapWithChoice_ResolvesToExactlyTheMatchingInstant()
    {
        TimeZoneInfo zone = Zone();
        Gen.Select(s_genLocal, s_genOccurrence).Sample(
            sample =>
            {
                (DateTime local, AmbiguousOccurrence occurrence) = sample;
                if (!zone.IsAmbiguousTime(local))
                {
                    return true;
                }

                TimeSpan expectedOffset = occurrence == AmbiguousOccurrence.First ? DaylightOffset(zone) : StandardOffset(zone);
                SchedulingZoneResolution first = SchedulingZoneResolver.Resolve(local, ZoneId, AmbiguousOccurrence.First);
                SchedulingZoneResolution second = SchedulingZoneResolver.Resolve(local, ZoneId, AmbiguousOccurrence.Second);
                SchedulingZoneResolution chosen = SchedulingZoneResolver.Resolve(local, ZoneId, occurrence);

                return first is SchedulingZoneResolution.Resolved firstResolved
                    && second is SchedulingZoneResolution.Resolved secondResolved
                    && chosen is SchedulingZoneResolution.Resolved resolved
                    && firstResolved.Schedule.Utc < secondResolved.Schedule.Utc
                    && secondResolved.Schedule.Utc - firstResolved.Schedule.Utc == TimeSpan.FromHours(1)
                    && resolved.Schedule.Utc == UtcOf(local, expectedOffset)
                    && resolved.Schedule.Offset == expectedOffset
                    && resolved.Schedule.Occurrence == occurrence;
            },
            iter: Iterations);
    }

    [Fact]
    public void Resolve_UnambiguousValidLocalTime_ResolvesToLocalMinusOffsetAndRoundTrips()
    {
        TimeZoneInfo zone = Zone();
        Gen.Select(s_genLocal, s_genOptionalOccurrence).Sample(
            sample =>
            {
                (DateTime local, AmbiguousOccurrence? occurrence) = sample;
                if (!IsUnambiguousValid(zone, local))
                {
                    return true;
                }

                TimeSpan offset = zone.GetUtcOffset(local);
                SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(local, ZoneId, occurrence);

                return result is SchedulingZoneResolution.Resolved resolved
                    && resolved.Schedule.Utc == UtcOf(local, offset)
                    && resolved.Schedule.Occurrence is null
                    && TimeZoneInfo.ConvertTime(resolved.Schedule.Utc, zone).DateTime == local;
            },
            iter: Iterations);
    }

    [Fact]
    public void Resolve_AnyResolvedSchedule_CarriesLocalZoneAndUtcConsistently()
    {
        TimeZoneInfo zone = Zone();
        Gen.Select(s_genLocal, s_genOptionalOccurrence).Sample(
            sample =>
            {
                (DateTime local, AmbiguousOccurrence? occurrence) = sample;

                SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(local, ZoneId, occurrence);
                if (result is not SchedulingZoneResolution.Resolved resolved)
                {
                    return true;
                }

                ResolvedSchedule schedule = resolved.Schedule;
                return schedule.LocalDateTime == local
                    && schedule.ZoneId == ZoneId
                    && schedule.Utc.Offset == TimeSpan.Zero
                    && schedule.Utc == UtcOf(local, schedule.Offset)
                    && TimeZoneInfo.ConvertTime(schedule.Utc, zone).DateTime == local
                    && zone.GetUtcOffset(schedule.Utc) == schedule.Offset;
            },
            iter: Iterations);
    }

    [Fact]
    public void Resolve_OutcomeKind_MatchesTheOracleClassificationOfTheLocalTime()
    {
        TimeZoneInfo zone = Zone();
        Gen.Select(s_genLocal, s_genOptionalOccurrence).Sample(
            sample =>
            {
                (DateTime local, AmbiguousOccurrence? occurrence) = sample;

                SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(local, ZoneId, occurrence);

                if (zone.IsInvalidTime(local))
                {
                    return result is SchedulingZoneResolution.RejectedGap;
                }

                if (zone.IsAmbiguousTime(local))
                {
                    return occurrence is null
                        ? result is SchedulingZoneResolution.NeedsOccurrenceChoice
                        : result is SchedulingZoneResolution.Resolved;
                }

                return result is SchedulingZoneResolution.Resolved;
            },
            iter: Iterations);
    }

    [Fact]
    public void Resolve_UnambiguousValidTimes_AreStrictlyMonotonicInUtc()
    {
        TimeZoneInfo zone = Zone();
        Gen.Select(s_genLocal, Gen.Int[1, 3 * MinutesPerDay]).Sample(
            sample =>
            {
                (DateTime start, int deltaMinutes) = sample;
                DateTime earlier = NextUnambiguousValid(zone, start);
                DateTime later = NextUnambiguousValid(zone, earlier.AddMinutes(deltaMinutes));

                SchedulingZoneResolution earlierResult = SchedulingZoneResolver.Resolve(earlier, ZoneId);
                SchedulingZoneResolution laterResult = SchedulingZoneResolver.Resolve(later, ZoneId);

                return IsUnambiguousValid(zone, earlier)
                    && IsUnambiguousValid(zone, later)
                    && earlier < later
                    && earlierResult is SchedulingZoneResolution.Resolved earlierResolved
                    && laterResult is SchedulingZoneResolution.Resolved laterResolved
                    && earlierResolved.Schedule.Utc < laterResolved.Schedule.Utc;
            },
            iter: Iterations);
    }

    [Fact]
    public void Resolve_InvalidZoneId_IsAlwaysInvalidZone()
    {
        Gen<string?> genInvalidZoneId = Gen.Frequency(
            (1, Gen.OneOfConst<string?>(null, string.Empty, " ", "UTC ", "Pacific Standard Time", "America/Los Angeles", "Los_Angeles")),
            (3, Gen.Int[0, 1_000_000].Select(n => (string?)$"Nowhere{n}/Zone{n}")));

        Gen.Select(s_genLocal, genInvalidZoneId, s_genOptionalOccurrence).Sample(
            sample =>
            {
                (DateTime local, string? zoneId, AmbiguousOccurrence? occurrence) = sample;

                SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(local, zoneId, occurrence);

                return result is SchedulingZoneResolution.InvalidZone invalid && invalid.ZoneId == zoneId;
            },
            iter: Iterations);
    }

    [Fact]
    public void Resolve_DateTimeKind_NeverChangesTheResult()
    {
        Gen.Select(s_genLocal, s_genKind, s_genOptionalOccurrence).Sample(
            sample =>
            {
                (DateTime local, DateTimeKind kind, AmbiguousOccurrence? occurrence) = sample;
                DateTime withKind = DateTime.SpecifyKind(local, kind);

                SchedulingZoneResolution baseline = SchedulingZoneResolver.Resolve(local, ZoneId, occurrence);
                SchedulingZoneResolution result = SchedulingZoneResolver.Resolve(withKind, ZoneId, occurrence);

                return baseline.Equals(result);
            },
            iter: Iterations);
    }
}
