namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// An Owner-entered local schedule time resolved to UTC. All three of the local value, the zone id and the UTC
/// instant are kept so the approval can persist them together (requirement 25.2).
/// </summary>
/// <param name="LocalDateTime">The wall-clock value the Owner entered, with an unspecified kind.</param>
/// <param name="ZoneId">The IANA zone id the local value was interpreted in.</param>
/// <param name="Utc">The resolved instant, with a zero offset.</param>
/// <param name="Offset">The UTC offset of the zone that was applied to the local value.</param>
/// <param name="Occurrence">The occurrence used for a repeated time, or null when the local time was unambiguous.</param>
public sealed record ResolvedSchedule(
    DateTime LocalDateTime,
    string ZoneId,
    DateTimeOffset Utc,
    TimeSpan Offset,
    AmbiguousOccurrence? Occurrence);
