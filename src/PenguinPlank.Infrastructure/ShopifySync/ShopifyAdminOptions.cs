namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>Server-side options of the read-only Shopify GraphQL Admin API client.</summary>
public sealed class ShopifyAdminOptions
{
    /// <summary>The configuration section the options bind from.</summary>
    public const string SectionName = "Shopify";

    /// <summary>The configuration section that holds access tokens, keyed by credential reference.</summary>
    public const string AccessTokensSectionName = SectionName + ":AccessTokens";

    /// <summary>
    /// The configuration section that holds each credential reference's app <c>ClientId</c> and <c>ClientSecret</c>, used to
    /// request short-lived access tokens. A reference with client credentials does not use a fixed access token.
    /// </summary>
    public const string ClientCredentialsSectionName = SectionName + ":ClientCredentials";

    /// <summary>Gets or sets the Admin API version used when a connection has none.</summary>
    public string DefaultApiVersion { get; set; } = "2025-01";

    /// <summary>Gets or sets how many times a throttled request is retried.</summary>
    public int MaxThrottleRetries { get; set; } = 3;

    /// <summary>Gets or sets the request timeout in seconds.</summary>
    public int RequestTimeoutSeconds { get; set; } = 60;

    /// <summary>Gets or sets how often open Shopify orders are read automatically, in minutes. Zero turns the automatic sync off.</summary>
    public int OrderSyncIntervalMinutes { get; set; } = 15;

    /// <summary>Gets or sets how long after startup the first automatic order read waits, in seconds.</summary>
    public int OrderSyncStartDelaySeconds { get; set; } = 30;

    /// <summary>Gets whether the values are usable.</summary>
    /// <returns><see langword="true"/> when every value is valid.</returns>
    public bool IsValid()
    {
        return !string.IsNullOrWhiteSpace(DefaultApiVersion) && MaxThrottleRetries >= 0 && RequestTimeoutSeconds > 0
            && OrderSyncIntervalMinutes >= 0 && OrderSyncStartDelaySeconds >= 0;
    }
}
