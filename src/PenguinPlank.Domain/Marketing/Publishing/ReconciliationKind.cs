namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The result class of a reconciliation match. The numeric values are pinned.</summary>
public enum ReconciliationKind
{
    /// <summary>Exactly one remote post is the attempt's post.</summary>
    Matched = 0,

    /// <summary>No remote post is the attempt's post and the read succeeded.</summary>
    NoMatch = 1,

    /// <summary>Two or more remote posts qualify, so the Owner must review.</summary>
    Ambiguous = 2,
}
