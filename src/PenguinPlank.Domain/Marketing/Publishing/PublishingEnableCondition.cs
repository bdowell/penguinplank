namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>A condition that must hold before publishing may be enabled.</summary>
public enum PublishingEnableCondition
{
    /// <summary>The Owner has not confirmed the Instagram account type.</summary>
    InstagramAccountTypeConfirmation = 0,

    /// <summary>The Owner has not confirmed the Page Publishing Authorization status.</summary>
    PageAuthorizationConfirmation = 1,

    /// <summary>The Owner has not confirmed the Page two-factor status.</summary>
    TwoFactorConfirmation = 2,

    /// <summary>The connection is not Active.</summary>
    ActiveConnection = 3,
}
