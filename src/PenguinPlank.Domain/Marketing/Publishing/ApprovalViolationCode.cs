namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The rule a draft breaks before it can be approved.</summary>
public enum ApprovalViolationCode
{
    /// <summary>The draft does not have exactly one chosen photo.</summary>
    PhotoCountNotOne = 0,

    /// <summary>The caption is empty or blank.</summary>
    CaptionEmpty = 1,

    /// <summary>The caption is longer than the platform allows.</summary>
    CaptionTooLong = 2,

    /// <summary>The planned time is earlier than the minimum lead time ahead.</summary>
    PlannedTimeTooSoon = 3,

    /// <summary>A current warning has not been acknowledged.</summary>
    WarningNotAcknowledged = 4,

    /// <summary>The Owner has not confirmed the final prepared image.</summary>
    ImageNotConfirmed = 5,

    /// <summary>The source is an event and no post intent was chosen.</summary>
    IntentMissing = 6,

    /// <summary>The source is not an event but a post intent was supplied.</summary>
    IntentNotApplicable = 7,

    /// <summary>The source is an event and its start and end instants are not available.</summary>
    EventTimesUnavailable = 8,

    /// <summary>The planned time is outside the chosen intent's window.</summary>
    PlannedTimeOutsideIntentWindow = 9,

    /// <summary>The content is already stale at approval.</summary>
    ContentStale = 10,
}
