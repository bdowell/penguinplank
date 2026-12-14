namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The result category of a publishing quota evaluation.</summary>
public enum PublishQuotaOutcome
{
    /// <summary>At least one more publish is allowed.</summary>
    Available = 0,

    /// <summary>The quota is used up until the window resets.</summary>
    Exhausted = 1,

    /// <summary>The platform reading was negative or otherwise unusable. No quota may be assumed, so no container is created.</summary>
    Unreadable = 2,
}
