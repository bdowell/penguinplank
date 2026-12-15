namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>Which stored token of a connection. Stored as the member name; the numeric values are pinned.</summary>
public enum MetaTokenKind
{
    /// <summary>The long-lived user token.</summary>
    User = 0,

    /// <summary>The Page token.</summary>
    Page = 1,
}
