namespace PenguinPlank.Application.Integrations.Webhooks;

/// <summary>
/// The outcome of verifying a provider callback's signature or authentication.
/// </summary>
public sealed record WebhookVerification
{
    /// <summary>The signature state recorded on an accepted delivery.</summary>
    public const string VerifiedSignatureState = "Verified";

    private WebhookVerification(bool isAuthentic, DeliveryKey? deliveryKey, string? account)
    {
        IsAuthentic = isAuthentic;
        DeliveryKey = deliveryKey;
        Account = account;
    }

    /// <summary>Whether the callback is authentic.</summary>
    public bool IsAuthentic { get; }

    /// <summary>The provider delivery key; present exactly when the callback is authentic.</summary>
    public DeliveryKey? DeliveryKey { get; }

    /// <summary>
    /// The provider account or shop the callback is for, when the verifier authenticated one.
    /// Only a value covered by the signature may be supplied; it selects among several connections
    /// of the same platform.
    /// </summary>
    public string? Account { get; }

    /// <summary>Creates an authentic outcome carrying the provider's delivery key.</summary>
    /// <param name="deliveryKey">The provider delivery key used for deduplication.</param>
    /// <param name="account">The authenticated provider account, or null when the scheme has none.</param>
    /// <returns>An authentic verification.</returns>
    public static WebhookVerification Authentic(DeliveryKey deliveryKey, string? account = null)
        => new(true, deliveryKey, account);

    /// <summary>Creates a rejected outcome for a missing, invalid, forged, or replayed callback.</summary>
    /// <returns>A rejected verification.</returns>
    public static WebhookVerification Rejected() => new(false, null, null);
}
