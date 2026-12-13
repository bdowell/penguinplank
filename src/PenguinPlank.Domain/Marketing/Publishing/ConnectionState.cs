namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The state of the connection to Meta. Stored as the member name; the numeric values are pinned.</summary>
public enum ConnectionState
{
    /// <summary>No connection has been made.</summary>
    NotConnected = 0,

    /// <summary>Connected and usable.</summary>
    Active = 1,

    /// <summary>The token is expiring or expired and needs renewal.</summary>
    NeedsRenewal = 2,

    /// <summary>The connection needs Owner action, for example a missing scope.</summary>
    NeedsAttention = 3,
}
