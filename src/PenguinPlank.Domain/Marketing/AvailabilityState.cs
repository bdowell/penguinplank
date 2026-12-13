namespace PenguinPlank.Domain.Marketing;

/// <summary>Whether a variant can honestly be announced as in stock.</summary>
public enum AvailabilityState
{
    /// <summary>Fresh stock data shows a sellable quantity above zero.</summary>
    Available = 0,

    /// <summary>The sellable quantity is zero or below.</summary>
    OutOfStock = 1,

    /// <summary>The last stock sync is older than the freshness limit.</summary>
    Stale = 2,

    /// <summary>A stock quantity needed for the decision is not known.</summary>
    Unknown = 3,
}
