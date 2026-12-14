namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Pure conversions from an event's local wall-clock times to UTC instants.</summary>
public static class EventLocalTime
{
    /// <summary>
    /// Converts a wall-clock time in a zone to UTC. A time skipped by a forward clock change moves forward by
    /// whole hours until it exists; a time repeated by a backward clock change resolves to its first occurrence.
    /// </summary>
    /// <param name="local">The wall-clock time. Its kind is ignored.</param>
    /// <param name="zone">The time zone.</param>
    /// <returns>The instant, with a zero offset.</returns>
    public static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        DateTime unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(unspecified))
        {
            unspecified = unspecified.AddHours(1);
        }

        TimeSpan offset = zone.IsAmbiguousTime(unspecified)
            ? zone.GetAmbiguousTimeOffsets(unspecified).Max()
            : zone.GetUtcOffset(unspecified);
        return new DateTimeOffset(unspecified, offset).ToUniversalTime();
    }

    /// <summary>Returns the start of the local calendar day after the given wall-clock time, as a UTC instant.</summary>
    /// <param name="local">A wall-clock time in <paramref name="zone"/>. Its kind is ignored.</param>
    /// <param name="zone">The time zone.</param>
    /// <returns>The next local midnight, which is always after the instant of <paramref name="local"/>.</returns>
    public static DateTimeOffset NextLocalMidnightUtc(DateTime local, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return ToUtc(local.Date.AddDays(1), zone);
    }
}
