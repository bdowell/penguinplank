namespace PenguinPlank.Domain.Dashboard;

/// <summary>An Event considered for the dashboard's upcoming-events panel.</summary>
/// <param name="EventId">The Event id.</param>
/// <param name="StartInstant">The Event start instant (stored anchored in the Event timezone).</param>
/// <param name="EndInstant">The Event end instant; an Event that has started but not ended is still upcoming.</param>
public sealed record UpcomingEventCandidate(Guid EventId, DateTimeOffset StartInstant, DateTimeOffset? EndInstant = null);

/// <summary>Selects the next upcoming Events for the dashboard (requirements 13.1, 13.11).</summary>
public static class UpcomingEventPolicy
{
    /// <summary>
    /// Returns the Events whose start is at or after <paramref name="nowUtc"/>, ordered by start instant and then by id.
    /// </summary>
    /// <remarks>
    /// Start instants are absolute instants, so the Event timezone is already applied when the start is stored and
    /// comparison against <paramref name="nowUtc"/> is unambiguous. Excluding canceled or closed Events is the
    /// caller's decision, made before candidates are passed in.
    /// </remarks>
    /// <param name="candidates">The Events to consider.</param>
    /// <param name="nowUtc">The current instant, from an injected <see cref="TimeProvider"/>.</param>
    /// <param name="maximumCount">The maximum number of Events to return, or <see langword="null"/> for all.</param>
    /// <returns>The upcoming Events in start order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="candidates"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maximumCount"/> is negative.</exception>
    public static IReadOnlyList<UpcomingEventCandidate> Select(
        IEnumerable<UpcomingEventCandidate> candidates,
        DateTimeOffset nowUtc,
        int? maximumCount = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (maximumCount is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumCount), "The maximum count must not be negative.");
        }

        IEnumerable<UpcomingEventCandidate> upcoming = candidates
            .Where(candidate => (candidate.EndInstant is DateTimeOffset end && end > candidate.StartInstant ? end : candidate.StartInstant) >= nowUtc)
            .OrderBy(candidate => candidate.StartInstant)
            .ThenBy(candidate => candidate.EventId);

        return (maximumCount is { } limit ? upcoming.Take(limit) : upcoming).ToList();
    }
}
