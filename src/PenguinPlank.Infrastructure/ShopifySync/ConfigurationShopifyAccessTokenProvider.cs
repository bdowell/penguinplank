using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;
namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>
/// Gets Shopify access tokens from server configuration (environment variables, user secrets, or a secret store), keyed by
/// the credential reference stored on the connection. When the reference has a client ID and secret, the provider asks the
/// store for a token with Shopify's client credentials grant and reuses it from <see cref="ShopifyAccessTokenCache"/> until
/// shortly before it expires; otherwise it uses a fixed access token. No token or secret is stored in the database, sent to
/// a client, or put in an error.
/// </summary>
public sealed partial class ConfigurationShopifyAccessTokenProvider : IShopifyAccessTokenProvider
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ShopifyAccessTokenCache _cache;

    /// <summary>Creates the provider.</summary>
    /// <param name="httpClient">The client for token requests. Its base address is not used.</param>
    /// <param name="configuration">The server configuration.</param>
    /// <param name="cache">The app-wide token cache.</param>
    public ConfigurationShopifyAccessTokenProvider(HttpClient httpClient, IConfiguration configuration, ShopifyAccessTokenCache cache)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(cache);
        _httpClient = httpClient;
        _configuration = configuration;
        _cache = cache;
    }

    /// <inheritdoc />
    public async Task<Result<string>> GetAccessTokenAsync(string shopHost, string credentialReference, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shopHost);
        ArgumentException.ThrowIfNullOrWhiteSpace(credentialReference);
        IConfigurationSection client = _configuration.GetSection(ShopifyAdminOptions.ClientCredentialsSectionName).GetSection(credentialReference);
        string? clientId = client["ClientId"];
        string? clientSecret = client["ClientSecret"];
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            string? token = _configuration.GetSection(ShopifyAdminOptions.AccessTokensSectionName)[credentialReference];
            return string.IsNullOrWhiteSpace(token)
                ? Result.Failure<string>(ErrorCode.Validation, "No Shopify access token or client credentials are configured for the connection.")
                : Result.Success(token);
        }

        // The secret is only ever sent to the store's own Shopify host.
        string host = shopHost.Trim().ToLowerInvariant();
        if (!ShopifyHostPattern().IsMatch(host))
        {
            return Result.Failure<string>(ErrorCode.Validation, "The Shopify connection account is not a myshopify.com store.");
        }

        string key = Key(host, credentialReference);
        if (_cache.TryGet(key) is string cached)
        {
            return Result.Success(cached);
        }

        SemaphoreSlim gate = _cache.GateFor(key);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Another request may have fetched a token while this one waited.
            if (_cache.TryGet(key) is string fetched)
            {
                return Result.Success(fetched);
            }

            Result<IssuedToken> requested = await RequestTokenAsync(host, clientId.Trim(), clientSecret.Trim(), cancellationToken).ConfigureAwait(false);
            if (requested.IsFailure)
            {
                return Result.Failure<string>(requested.Error);
            }

            _cache.Store(key, requested.Value.Token, requested.Value.ExpiresInSeconds);
            return Result.Success(requested.Value.Token);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public void Forget(string shopHost, string credentialReference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shopHost);
        ArgumentException.ThrowIfNullOrWhiteSpace(credentialReference);
        _cache.Forget(Key(shopHost.Trim().ToLowerInvariant(), credentialReference));
    }

    private static string Key(string host, string credentialReference) => host + "|" + credentialReference;

    private async Task<Result<IssuedToken>> RequestTokenAsync(string host, string clientId, string clientSecret, CancellationToken cancellationToken)
    {
        var endpoint = new Uri($"https://{host}/admin/oauth/access_token");
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
        });
        try
        {
            using HttpResponseMessage response = await _httpClient.PostAsync(endpoint, content, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return Result.Failure<IssuedToken>(ErrorCode.ShopifySyncFailed,
                    "Shopify refused the app's client ID or secret. Check them, and that the app is installed on the store.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return Result.Failure<IssuedToken>(ErrorCode.ShopifySyncFailed, $"Shopify did not issue an access token (HTTP {(int)response.StatusCode}).");
            }

            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            JsonElement root = document.RootElement;
            string? token = root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("access_token", out JsonElement tokenElement)
                && tokenElement.ValueKind == JsonValueKind.String
                    ? tokenElement.GetString()
                    : null;
            if (string.IsNullOrWhiteSpace(token))
            {
                return Result.Failure<IssuedToken>(ErrorCode.ShopifySyncFailed, "Shopify returned no access token.");
            }

            long? expiresIn = root.TryGetProperty("expires_in", out JsonElement expires) && expires.ValueKind == JsonValueKind.Number && expires.TryGetInt64(out long value)
                ? value
                : null;
            return Result.Success(new IssuedToken(token, expiresIn));
        }
        catch (HttpRequestException)
        {
            return Result.Failure<IssuedToken>(ErrorCode.ShopifySyncFailed, "Shopify could not be reached for an access token.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result.Failure<IssuedToken>(ErrorCode.ShopifySyncFailed, "Shopify did not issue an access token in time.");
        }
        catch (JsonException)
        {
            return Result.Failure<IssuedToken>(ErrorCode.ShopifySyncFailed, "Shopify returned an access token response that could not be read.");
        }
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,60}\.myshopify\.com$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex ShopifyHostPattern();

    private sealed record IssuedToken(string Token, long? ExpiresInSeconds);
}

