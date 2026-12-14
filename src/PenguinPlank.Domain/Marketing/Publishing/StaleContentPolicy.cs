namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Decides whether an approved snapshot has gone stale. Pure.</summary>
public static class StaleContentPolicy
{
    /// <summary>Evaluates the snapshot at an instant.</summary>
    /// <remarks>
    /// Expiry rules apply at both check points: Announcement at or after the start, HappeningNow at or after the
    /// end boundary, and availability older than the window (a capture exactly as old as the window is fresh,
    /// the same rule as <see cref="SocialAvailabilityPolicy"/>). Not-yet-valid rules apply to
    /// <see cref="StaleCheckPoint.PublishCall"/> only: HappeningNow before the start and Recap before the end
    /// boundary. A snapshot without intent, or a Recap at or after its end boundary, is never stale because of event times.
    /// A snapshot that has a post intent but no event instants fails closed with <see cref="StaleRule.EventTimesUnavailable"/>: an event post must never pass because its timing is missing.
    /// A snapshot without intent (a non-event source) ignores <paramref name="instants"/>.
    /// </remarks>
    /// <param name="snapshot">The snapshot values.</param>
    /// <param name="instants">The event instants. Required when the snapshot has a post intent; ignored otherwise.</param>
    /// <param name="now">The current instant.</param>
    /// <param name="availabilityStalenessWindow">The longest acceptable age of the availability capture. Must not be negative.</param>
    /// <param name="checkPoint">The check point.</param>
    /// <returns>Fresh, or Stale with the first rule that applied.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The window is negative or the check point is unknown.</exception>
    public static StaleContentResult Evaluate(
        StaleContentInput snapshot,
        EventInstants? instants,
        DateTimeOffset now,
        TimeSpan availabilityStalenessWindow,
        StaleCheckPoint checkPoint)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentOutOfRangeException.ThrowIfLessThan(availabilityStalenessWindow, TimeSpan.Zero);
        if (!Enum.IsDefined(checkPoint))
        {
            throw new ArgumentOutOfRangeException(nameof(checkPoint));
        }

        bool isPublishCall = checkPoint == StaleCheckPoint.PublishCall;
        if (snapshot.Intent is PostIntent intent)
        {
            if (instants is null)
            {
                return StaleContentResult.Stale(StaleRule.EventTimesUnavailable);
            }

            StaleRule? eventRule = EvaluateEventRule(intent, instants, now, isPublishCall);
            if (eventRule is StaleRule rule)
            {
                return StaleContentResult.Stale(rule);
            }
        }

        if (snapshot.AvailabilityCapturedAtUtc is DateTimeOffset capturedAt
            && now - capturedAt > availabilityStalenessWindow)
        {
            return StaleContentResult.Stale(StaleRule.AvailabilityAged);
        }

        return StaleContentResult.Fresh;
    }

    private static StaleRule? EvaluateEventRule(PostIntent intent, EventInstants instants, DateTimeOffset now, bool isPublishCall)
    {
        switch (intent)
        {
            case PostIntent.Announcement:
                return now >= instants.StartUtc ? StaleRule.AnnouncementEventStarted : null;
            case PostIntent.HappeningNow:
                if (now >= instants.EndBoundaryUtc)
                {
                    return StaleRule.HappeningNowEventEnded;
                }

                return isPublishCall && now < instants.StartUtc ? StaleRule.HappeningNowNotStarted : null;
            case PostIntent.Recap:
                return isPublishCall && now < instants.EndBoundaryUtc ? StaleRule.RecapEventNotEnded : null;
            default:
                throw new ArgumentOutOfRangeException(nameof(intent));
        }
    }
}
