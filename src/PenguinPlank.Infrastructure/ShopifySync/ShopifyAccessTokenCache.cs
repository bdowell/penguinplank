using System.Collections.Concurrent;
namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>
/// Holds the short-lived Shopify access tokens requested with client credentials, per store host and credential reference,
/// until shortly before they expire. It lives for the whole app, so register it as a singleton. Tokens stay in memory only.
/// </summary>
public sealed class ShopifyAccessTokenCache
{
    // A token is renewed this long before Shopify says it expires, so a request never starts with a token about to lapse.
    private static readonly TimeSpan s_renewBefore = TimeSpan.FromMinutes(5);

    // Used when Shopify does not say how long a token lasts.
    private static readonly TimeSpan s_defaultLifetime = TimeSpan.FromHours(1);

    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, CachedToken> _tokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);

    /// <summary>Creates the cache.</summary>
    /// <param name="timeProvider">The clock used for token expiry.</param>
    public ShopifyAccessTokenCache(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>Gets a token that does not need renewing yet.</summary>
    /// <param name="key">The store host and credential reference.</param>
    /// <returns>The token, or <see langword="null"/> when a new one is needed.</returns>
    public string? TryGet(string key) =>
        _tokens.TryGetValue(key, out CachedToken? token) && _timeProvider.GetUtcNow() < token.RenewAtUtc ? token.Token : null;

    /// <summary>Gets the lock that lets one request at a time ask Shopify for a key's token.</summary>
    /// <param name="key">The store host and credential reference.</param>
    /// <returns>The lock.</returns>
    public SemaphoreSlim GateFor(string key) => _gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));

    /// <summary>Keeps a token Shopify just issued.</summary>
    /// <param name="key">The store host and credential reference.</param>
    /// <param name="token">The token.</param>
    /// <param name="expiresInSeconds">The lifetime Shopify reported, if any.</param>
    public void Store(string key, string token, long? expiresInSeconds) =>
        _tokens[key] = new CachedToken(token, RenewAt(_timeProvider.GetUtcNow(), expiresInSeconds));

    /// <summary>Drops a key's token.</summary>
    /// <param name="key">The store host and credential reference.</param>
    public void Forget(string key) => _tokens.TryRemove(key, out _);

    /// <summary>Decides when a token must be renewed from the lifetime Shopify reported.</summary>
    /// <param name="issuedAtUtc">When the token was received.</param>
    /// <param name="expiresInSeconds">The lifetime Shopify reported, or <see langword="null"/> when it reported none.</param>
    /// <returns>The time from which a new token is requested.</returns>
    public static DateTimeOffset RenewAt(DateTimeOffset issuedAtUtc, long? expiresInSeconds)
    {
        TimeSpan lifetime = expiresInSeconds is long seconds && seconds > 0 ? TimeSpan.FromSeconds(seconds) : s_defaultLifetime;
        TimeSpan margin = lifetime > s_renewBefore * 2 ? s_renewBefore : lifetime / 2;
        return issuedAtUtc + lifetime - margin;
    }

    private sealed record CachedToken(string Token, DateTimeOffset RenewAtUtc);
}
