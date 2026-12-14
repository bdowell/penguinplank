namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The typed outcome of resolving an Owner-entered local schedule time.</summary>
public abstract record SchedulingZoneResolution
{
    private SchedulingZoneResolution()
    {
    }

    /// <summary>The local time resolved to exactly one UTC instant.</summary>
    /// <param name="Schedule">The resolved schedule.</param>
    public sealed record Resolved(ResolvedSchedule Schedule) : SchedulingZoneResolution;

    /// <summary>The local time does not exist because a forward clock change skips it (requirement 25.3).</summary>
    /// <param name="SuggestedLocalDateTime">The first valid local time after the gap. A suggestion only; never chosen.</param>
    public sealed record RejectedGap(DateTime SuggestedLocalDateTime) : SchedulingZoneResolution;

    /// <summary>The local time occurs twice because of a backward clock change; the Owner must choose (requirement 25.4).</summary>
    /// <param name="FirstUtc">The earlier instant (daylight offset).</param>
    /// <param name="SecondUtc">The later instant (standard offset).</param>
    /// <param name="DefaultChoice">The pre-selected choice, always <see cref="AmbiguousOccurrence.First"/>.</param>
    public sealed record NeedsOccurrenceChoice(
        DateTimeOffset FirstUtc,
        DateTimeOffset SecondUtc,
        AmbiguousOccurrence DefaultChoice) : SchedulingZoneResolution;

    /// <summary>The zone id is empty, not an IANA id, or unknown on this host.</summary>
    /// <param name="ZoneId">The rejected id as supplied.</param>
    public sealed record InvalidZone(string? ZoneId) : SchedulingZoneResolution;
}
