namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>Whether the Meta app and connected account are visible beyond role users. Stored as the member name; the numeric values are pinned.</summary>
public enum MetaVisibilityStatus
{
    /// <summary>Not known.</summary>
    Unknown = 0,

    /// <summary>Visible to role users only (Development mode).</summary>
    RoleUsersOnly = 1,

    /// <summary>Publicly visible (Live mode).</summary>
    Public = 2,
}
