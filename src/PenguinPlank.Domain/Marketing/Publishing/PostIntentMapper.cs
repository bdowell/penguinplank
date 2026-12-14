namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Maps an event draft to a suggested post intent. The suggestion is shown to the Owner and is never recorded
/// as chosen. No template is added: every intent reuses the planner's <see cref="SocialTemplate.MarketAnnouncement"/>.
/// </summary>
public static class PostIntentMapper
{
    /// <summary>Returns true when a post intent applies to the source type.</summary>
    /// <param name="sourceType">The draft's source type.</param>
    /// <returns><see langword="true"/> only for <see cref="SocialSourceType.Event"/>.</returns>
    public static bool Applies(SocialSourceType sourceType) => sourceType == SocialSourceType.Event;

    /// <summary>Suggests the intent whose window contains the current time.</summary>
    /// <param name="instants">The event start and exclusive end boundary.</param>
    /// <param name="now">The current instant.</param>
    /// <returns>
    /// Announcement when <c>now &lt; StartUtc</c>, HappeningNow when <c>StartUtc &lt;= now &lt; EndBoundaryUtc</c>,
    /// and Recap when <c>now &gt;= EndBoundaryUtc</c>.
    /// </returns>
    public static PostIntent Suggest(EventInstants instants, DateTimeOffset now) => IntentWindow.Classify(instants, now);
}
