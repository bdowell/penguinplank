namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The outcome of evaluating a Meta token's expiry.</summary>
/// <param name="State">The detailed expiry state.</param>
/// <param name="ConnectionState">The resulting connection state: Active or NeedsRenewal.</param>
/// <param name="ExpiresAtUtc">The stored token expiry, or <see langword="null"/> when unknown. Shown to the Owner in warnings.</param>
/// <param name="DaysLeft">
/// The whole days left, rounded up, when the expiry is known and has not been reached; otherwise <see langword="null"/>.
/// </param>
public sealed record TokenExpiryStatus(
    TokenExpiryState State,
    ConnectionState ConnectionState,
    DateTimeOffset? ExpiresAtUtc,
    int? DaysLeft)
{
    /// <summary>Gets a value indicating whether the token may be used to publish. Only an Active connection may publish.</summary>
    public bool IsPublishable => ConnectionState == ConnectionState.Active;

    /// <summary>Gets a value indicating whether the Owner should see an advance warning that names the expiry date.</summary>
    public bool ShowsAdvanceWarning => State == TokenExpiryState.ActiveWarning;
}
