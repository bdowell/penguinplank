namespace PenguinPlank.Application.Integrations.Webhooks;

/// <summary>
/// A generic header-driven HMAC-SHA256 verifier for one provider. It is not registered in Phase A
/// (connectors are disabled); it exists so provider adapters and tests can reuse one verified
/// scheme.
/// </summary>
/// <remarks>
/// <para>
/// Scheme: the sender computes <c>HMAC-SHA256(secret, "{timestamp}.{deliveryId}.{body}")</c> and
/// sends the hex or base64 digest (optional <c>sha256=</c> prefix) in the signature header, with
/// the timestamp (decimal Unix seconds) and the delivery id in their own headers. The timestamp and
/// delivery id are therefore authenticated with the body, so a captured callback cannot be
/// replayed under a new delivery id or with a fresh timestamp.
/// </para>
/// <para>
/// A callback is rejected when its signature does not match (compared in constant time), when the
/// timestamp is missing or outside the <see cref="WebhookReplayOptions"/> window measured on the
/// injected <see cref="System.TimeProvider"/>, or when the delivery id is missing, too long, or
/// contains the <c>.</c> separator. A callback inside the window that is delivered twice is still
/// removed by the inbox's delivery-key deduplication.
/// </para>
/// </remarks>
public sealed class HmacWebhookSignatureVerifier : IWebhookSignatureVerifier
{
    private readonly string _provider;
    private readonly byte[] _secret;
    private readonly string _signatureHeaderName;
    private readonly string _deliveryKeyHeaderName;
    private readonly string _timestampHeaderName;
    private readonly System.TimeProvider _timeProvider;
    private readonly WebhookReplayOptions _replayOptions;

    /// <summary>Creates a verifier for one provider.</summary>
    /// <param name="provider">The provider route segment this verifier accepts.</param>
    /// <param name="secret">The shared secret bytes; non-empty.</param>
    /// <param name="signatureHeaderName">The header carrying the signature.</param>
    /// <param name="deliveryKeyHeaderName">The header carrying the unique delivery id.</param>
    /// <param name="timestampHeaderName">The header carrying the signed Unix-seconds timestamp.</param>
    /// <param name="timeProvider">The clock used for the replay window.</param>
    /// <param name="replayOptions">The replay window; must be valid.</param>
    /// <exception cref="System.ArgumentException">Thrown when an argument is empty or the options are invalid.</exception>
    public HmacWebhookSignatureVerifier(
        string provider,
        byte[] secret,
        string signatureHeaderName,
        string deliveryKeyHeaderName,
        string timestampHeaderName,
        System.TimeProvider timeProvider,
        WebhookReplayOptions replayOptions)
    {
        System.ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        System.ArgumentNullException.ThrowIfNull(secret);
        System.ArgumentException.ThrowIfNullOrWhiteSpace(signatureHeaderName);
        System.ArgumentException.ThrowIfNullOrWhiteSpace(deliveryKeyHeaderName);
        System.ArgumentException.ThrowIfNullOrWhiteSpace(timestampHeaderName);
        System.ArgumentNullException.ThrowIfNull(timeProvider);
        System.ArgumentNullException.ThrowIfNull(replayOptions);

        if (secret.Length == 0)
        {
            throw new System.ArgumentException("A webhook secret must not be empty.", nameof(secret));
        }

        if (!replayOptions.IsValid())
        {
            throw new System.ArgumentException("The webhook replay window is out of range.", nameof(replayOptions));
        }

        _provider = provider;
        _secret = (byte[])secret.Clone();
        _signatureHeaderName = signatureHeaderName;
        _deliveryKeyHeaderName = deliveryKeyHeaderName;
        _timestampHeaderName = timestampHeaderName;
        _timeProvider = timeProvider;
        _replayOptions = replayOptions;
    }

    /// <inheritdoc />
    public WebhookVerification Verify(WebhookCallback callback)
    {
        System.ArgumentNullException.ThrowIfNull(callback);

        if (!string.Equals(callback.Provider, _provider, System.StringComparison.OrdinalIgnoreCase))
        {
            return WebhookVerification.Rejected();
        }

        if (!callback.Headers.TryGetValue(_deliveryKeyHeaderName, out string? key)
            || string.IsNullOrWhiteSpace(key)
            || key.Length > DeliveryKey.MaxLength
            || !callback.Headers.TryGetValue(_timestampHeaderName, out string? timestamp))
        {
            return WebhookVerification.Rejected();
        }

        // The signature is checked first and in constant time; the window is checked only for a
        // signed timestamp, so an unauthenticated caller learns nothing about the clock.
        callback.Headers.TryGetValue(_signatureHeaderName, out string? signature);
        if (!HmacSha256Signature.IsValid(_secret, timestamp, key, callback.Body.Span, signature)
            || !WebhookReplayWindow.IsWithin(timestamp, _timeProvider.GetUtcNow(), _replayOptions))
        {
            return WebhookVerification.Rejected();
        }

        return WebhookVerification.Authentic(new DeliveryKey(key));
    }
}
