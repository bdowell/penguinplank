namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The rule that made an approved snapshot stale. Stored as the member name; the numeric values are pinned.</summary>
public enum StaleRule
{
    /// <summary>An Announcement at or after the event start.</summary>
    AnnouncementEventStarted = 0,

    /// <summary>A HappeningNow post at or after the end boundary.</summary>
    HappeningNowEventEnded = 1,

    /// <summary>The availability snapshot is older than the staleness window.</summary>
    AvailabilityAged = 2,

    /// <summary>A HappeningNow post before the event start. Publishing calls only.</summary>
    HappeningNowNotStarted = 3,

    /// <summary>A Recap before the end boundary. Publishing calls only.</summary>
    RecapEventNotEnded = 4,

    /// <summary>The snapshot has a post intent but the event start and end are unavailable. The policy fails closed.</summary>
    EventTimesUnavailable = 5,
}
