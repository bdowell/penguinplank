namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The status of a publish job. Stored as the member name; the numeric values are pinned.</summary>
public enum PublishStatus
{
    /// <summary>Waiting for its planned time.</summary>
    Scheduled = 0,

    /// <summary>Preparing media or a container.</summary>
    Preparing = 1,

    /// <summary>A publish call is under way.</summary>
    Publishing = 2,

    /// <summary>Live on the platform.</summary>
    Published = 3,

    /// <summary>Failed with a known outcome.</summary>
    Failed = 4,

    /// <summary>A publish call may have succeeded; the outcome needs reconciliation. Never treated as Failed.</summary>
    PublishingOutcomeUnknown = 5,

    /// <summary>Held and not eligible to run.</summary>
    Held = 6,

    /// <summary>Cancelled by the Owner.</summary>
    Cancelled = 7,
}
