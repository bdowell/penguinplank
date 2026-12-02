namespace PenguinPlank.Domain.Markets;

/// <summary>The lifecycle status of a market event.</summary>
public enum EventStatus
{
    Planned = 0,
    Applied = 1,
    Accepted = 2,
    InProgress = 3,
    Closed = 4,
    Canceled = 5,
}

