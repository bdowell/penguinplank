namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The Owner-entered confirmations of Page prerequisites. A null date means not yet confirmed.</summary>
/// <param name="InstagramAccountTypeConfirmedAtUtc">When the Owner confirmed the Instagram account is Business or Creator.</param>
/// <param name="PageAuthorizationConfirmedAtUtc">When the Owner confirmed the Page Publishing Authorization status.</param>
/// <param name="TwoFactorConfirmedAtUtc">When the Owner confirmed the Page two-factor status.</param>
public sealed record OwnerConfirmations(
    DateTimeOffset? InstagramAccountTypeConfirmedAtUtc,
    DateTimeOffset? PageAuthorizationConfirmedAtUtc,
    DateTimeOffset? TwoFactorConfirmedAtUtc)
{
    /// <summary>Gets the state with nothing confirmed.</summary>
    public static OwnerConfirmations None { get; } = new(null, null, null);
}
