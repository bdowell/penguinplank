namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The Instagram account type the Owner confirmed. Stored as the member name; the numeric values are pinned.</summary>
public enum MetaInstagramAccountType
{
    /// <summary>Not confirmed.</summary>
    Unknown = 0,

    /// <summary>A Business account.</summary>
    Business = 1,

    /// <summary>A Creator account.</summary>
    Creator = 2,
}
