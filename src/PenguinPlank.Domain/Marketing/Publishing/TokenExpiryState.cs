namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The detailed result of a Meta token expiry evaluation.</summary>
public enum TokenExpiryState
{
    /// <summary>The token is valid and outside every window.</summary>
    Active = 0,

    /// <summary>No expiry is stored and Meta has not reported the token invalid.</summary>
    ExpiryUnknown = 1,

    /// <summary>The token is valid and inside the advance-warning window. The Owner is warned; publishing continues.</summary>
    ActiveWarning = 2,

    /// <summary>The token has not expired but is inside the renewal window, so the connection needs renewal.</summary>
    RenewalWindow = 3,

    /// <summary>The stored expiry has been reached or passed.</summary>
    Expired = 4,

    /// <summary>Meta reported the token invalid, regardless of the stored expiry.</summary>
    InvalidatedByMeta = 5,
}
