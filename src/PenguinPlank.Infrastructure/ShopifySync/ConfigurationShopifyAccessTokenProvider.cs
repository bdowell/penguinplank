using Microsoft.Extensions.Configuration;
using PenguinPlank.Application.ShopifySync;

namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>
/// Reads Shopify access tokens from server configuration (environment variables, user secrets, or a secret store),
/// keyed by the credential reference stored on the connection. A token is never stored in the database or sent to a client.
/// </summary>
public sealed class ConfigurationShopifyAccessTokenProvider : IShopifyAccessTokenProvider
{
    private readonly IConfiguration _configuration;

    /// <summary>Creates the provider.</summary>
    /// <param name="configuration">The server configuration.</param>
    public ConfigurationShopifyAccessTokenProvider(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
    }

    /// <inheritdoc />
    public string? GetAccessToken(string credentialReference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(credentialReference);

        string? token = _configuration.GetSection(ShopifyAdminOptions.AccessTokensSectionName)[credentialReference];
        return string.IsNullOrWhiteSpace(token) ? null : token;
    }
}
