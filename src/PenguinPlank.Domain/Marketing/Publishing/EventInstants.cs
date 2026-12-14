namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The event times a post intent is judged against, as UTC instants.</summary>
/// <remarks>
/// <see cref="StartUtc"/> is inclusive for HappeningNow and exclusive for Announcement validity.
/// <see cref="EndBoundaryUtc"/> is exclusive for HappeningNow and inclusive for Recap.
/// </remarks>
public sealed record EventInstants
{
    /// <summary>Creates the pair.</summary>
    /// <param name="startUtc">The event start.</param>
    /// <param name="endBoundaryUtc">The exclusive end boundary. Must be after <paramref name="startUtc"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The end boundary is not after the start.</exception>
    public EventInstants(DateTimeOffset startUtc, DateTimeOffset endBoundaryUtc)
    {
        if (endBoundaryUtc <= startUtc)
        {
            throw new ArgumentOutOfRangeException(nameof(endBoundaryUtc), "The end boundary must be after the start.");
        }

        StartUtc = startUtc.ToUniversalTime();
        EndBoundaryUtc = endBoundaryUtc.ToUniversalTime();
    }

    /// <summary>The event start.</summary>
    public DateTimeOffset StartUtc { get; }

    /// <summary>The exclusive end boundary.</summary>
    public DateTimeOffset EndBoundaryUtc { get; }

    /// <summary>
    /// Builds the instants from the event's local wall-clock times. A missing end uses the next local midnight
    /// after the start, in the event's zone, as the exclusive end boundary (Owner decision 10).
    /// </summary>
    /// <param name="startLocal">The event start, local to <paramref name="zone"/>. Its kind is ignored.</param>
    /// <param name="endLocal">The event end, local to <paramref name="zone"/>, or <see langword="null"/> when the event has none.</param>
    /// <param name="zone">The event's time zone, already resolved by the caller with the planner's event-zone rule.</param>
    /// <returns>The instants.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An end is given that is not after the start.</exception>
    public static EventInstants FromLocal(DateTime startLocal, DateTime? endLocal, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        DateTimeOffset start = EventLocalTime.ToUtc(startLocal, zone);
        DateTimeOffset end = endLocal is DateTime endValue
            ? EventLocalTime.ToUtc(endValue, zone)
            : EventLocalTime.NextLocalMidnightUtc(startLocal, zone);
        return new EventInstants(start, end);
    }
}
