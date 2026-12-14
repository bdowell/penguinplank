namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The valid time window of each post intent, as one rule for approval and for publication.</summary>
public static class IntentWindow
{
    /// <summary>Returns the intent whose window contains the instant.</summary>
    /// <param name="instants">The event start and exclusive end boundary.</param>
    /// <param name="at">The instant to classify.</param>
    /// <returns>The matching intent.</returns>
    public static PostIntent Classify(EventInstants instants, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(instants);
        if (at < instants.StartUtc)
        {
            return PostIntent.Announcement;
        }

        return at < instants.EndBoundaryUtc ? PostIntent.HappeningNow : PostIntent.Recap;
    }

    /// <summary>
    /// Returns true when the instant lies inside the intent's window: Announcement before the start, HappeningNow
    /// from the start (inclusive) until the end boundary (exclusive), Recap at or after the end boundary.
    /// </summary>
    /// <param name="intent">The post intent.</param>
    /// <param name="instants">The event start and exclusive end boundary.</param>
    /// <param name="at">The planned time at approval, or the actual time before publication.</param>
    /// <returns><see langword="true"/> when the instant is inside the window.</returns>
    public static bool Contains(PostIntent intent, EventInstants instants, DateTimeOffset at)
    {
        return Classify(instants, at) == intent;
    }
}
