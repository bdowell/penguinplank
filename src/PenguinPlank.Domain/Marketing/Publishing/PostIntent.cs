namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>What an event post says about timing, chosen by the Owner at approval. Stored as the member name; the numeric values are pinned.</summary>
public enum PostIntent
{
    /// <summary>Before the event starts.</summary>
    Announcement = 0,

    /// <summary>While the event is under way.</summary>
    HappeningNow = 1,

    /// <summary>After the event has ended.</summary>
    Recap = 2,
}
