namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The state of an approval of the content to publish. Stored as the member name; the numeric values are pinned.</summary>
public enum ApprovalState
{
    /// <summary>Awaiting a decision.</summary>
    Pending = 0,

    /// <summary>Approved by the Owner.</summary>
    Approved = 1,

    /// <summary>Approved content that changed or became stale, so the approval no longer holds.</summary>
    Invalidated = 2,

    /// <summary>Withdrawn by the Owner.</summary>
    Withdrawn = 3,
}
