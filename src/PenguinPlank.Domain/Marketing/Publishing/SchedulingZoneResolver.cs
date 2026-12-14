namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Pure resolution of an Owner-entered local date and time plus an IANA zone id to a UTC instant (requirement 25).
/// It uses the <see cref="TimeZoneInfo"/> approach of <c>LocalDateConverter.ToStoredInstant</c>, but the scheduling
/// rules differ from the event-time rules: a skipped time is rejected instead of shifted, and a repeated time needs an
/// explicit occurrence. It never reads a clock.
/// </summary>
public static class SchedulingZoneResolver
{
    /// <summary>The IANA id used when the caller has no other zone configured.</summary>
    public const string DefaultZoneId = "America/Los_Angeles";

    private const string UtcZoneId = "UTC";
    private const int MaximumGapMinutes = 24 * 60;

    /// <summary>Resolves a local schedule time to UTC.</summary>
    /// <param name="localDateTime">The wall-clock value. Its kind is ignored.</param>
    /// <param name="zoneId">The IANA zone id, supplied by the caller (normally <see cref="DefaultZoneId"/>).</param>
    /// <param name="occurrence">
    /// The Owner's choice for a repeated time. Ignored when the time is not repeated. When null and the time is
    /// repeated, <see cref="SchedulingZoneResolution.NeedsOccurrenceChoice"/> is returned.
    /// </param>
    /// <returns>The typed outcome.</returns>
    public static SchedulingZoneResolution Resolve(
        DateTime localDateTime,
        string? zoneId,
        AmbiguousOccurrence? occurrence = null)
    {
        TimeZoneInfo? zone = FindIanaZone(zoneId);
        if (zone is null)
        {
            return new SchedulingZoneResolution.InvalidZone(zoneId);
        }

        DateTime wallClock = DateTime.SpecifyKind(localDateTime, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(wallClock))
        {
            return new SchedulingZoneResolution.RejectedGap(NextValidLocalTime(wallClock, zone));
        }

        if (!zone.IsAmbiguousTime(wallClock))
        {
            TimeSpan offset = zone.GetUtcOffset(wallClock);
            return Resolved(wallClock, zone.Id, offset, null);
        }

        TimeSpan[] offsets = zone.GetAmbiguousTimeOffsets(wallClock);
        TimeSpan firstOffset = offsets.Max();
        TimeSpan secondOffset = offsets.Min();
        if (occurrence is null)
        {
            return new SchedulingZoneResolution.NeedsOccurrenceChoice(
                ToUtc(wallClock, firstOffset),
                ToUtc(wallClock, secondOffset),
                AmbiguousOccurrence.First);
        }

        TimeSpan chosenOffset = occurrence == AmbiguousOccurrence.First ? firstOffset : secondOffset;
        return Resolved(wallClock, zone.Id, chosenOffset, occurrence);
    }

    private static SchedulingZoneResolution.Resolved Resolved(
        DateTime wallClock,
        string zoneId,
        TimeSpan offset,
        AmbiguousOccurrence? occurrence)
    {
        return new SchedulingZoneResolution.Resolved(
            new ResolvedSchedule(wallClock, zoneId, ToUtc(wallClock, offset), offset, occurrence));
    }

    private static DateTimeOffset ToUtc(DateTime wallClock, TimeSpan offset)
    {
        return new DateTimeOffset(wallClock, offset).ToUniversalTime();
    }

    private static DateTime NextValidLocalTime(DateTime wallClock, TimeZoneInfo zone)
    {
        DateTime candidate = new(wallClock.Year, wallClock.Month, wallClock.Day, wallClock.Hour, wallClock.Minute, 0, DateTimeKind.Unspecified);
        for (int step = 0; step < MaximumGapMinutes && zone.IsInvalidTime(candidate); step++)
        {
            candidate = candidate.AddMinutes(1);
        }

        return candidate;
    }

    /// <summary>
    /// Finds a zone by IANA id. Windows ids such as "Pacific Standard Time" are rejected (design D10: the zone is
    /// an IANA id), even where the host would resolve them.
    /// </summary>
    private static TimeZoneInfo? FindIanaZone(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId) || zoneId.Any(char.IsWhiteSpace))
        {
            return null;
        }

        if (zoneId != UtcZoneId && !zoneId.Contains('/', StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return null;
        }
        catch (InvalidTimeZoneException)
        {
            return null;
        }
    }
}
