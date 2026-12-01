using System.Security.Cryptography;
using System.Text;

namespace PenguinPlank.Application.Integrations.Webhooks;

/// <summary>
/// Pure HMAC-SHA256 signature check shared by provider verifiers.
/// </summary>
/// <remarks>
/// Accepts the signature as hex or base64, with an optional <c>sha256=</c> prefix, and compares in
/// constant time. A missing or malformed signature is simply invalid.
/// </remarks>
public static class HmacSha256Signature
{
    /// <summary>The separator between the timestamp, the delivery id and the body in signed content.</summary>
    public const char SignedContentSeparator = '.';

    private const string Prefix = "sha256=";

    /// <summary>Determines whether a signature header matches the HMAC-SHA256 of the body.</summary>
    /// <param name="secret">The shared secret.</param>
    /// <param name="body">The raw body the signature covers.</param>
    /// <param name="signature">The signature header value, or null.</param>
    /// <returns><see langword="true"/> when the signature matches.</returns>
    public static bool IsValid(
        System.ReadOnlySpan<byte> secret,
        System.ReadOnlySpan<byte> body,
        string? signature)
    {
        if (secret.IsEmpty || !TryParseSignature(signature, out byte[]? provided))
        {
            return false;
        }

        System.Span<byte> expected = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(secret, body, expected);

        return CryptographicOperations.FixedTimeEquals(expected, provided);
    }

    /// <summary>
    /// Determines whether a signature matches the HMAC-SHA256 of the signed content
    /// <c>{timestamp}.{deliveryId}.{body}</c>, so the timestamp and delivery id are authenticated
    /// together with the body.
    /// </summary>
    /// <param name="secret">The shared secret.</param>
    /// <param name="timestamp">The timestamp text exactly as sent (decimal Unix seconds).</param>
    /// <param name="deliveryId">The delivery id exactly as sent; it must not contain the separator.</param>
    /// <param name="body">The raw body.</param>
    /// <param name="signature">The signature header value, or null.</param>
    /// <returns><see langword="true"/> when the signature matches.</returns>
    public static bool IsValid(
        System.ReadOnlySpan<byte> secret,
        string timestamp,
        string deliveryId,
        System.ReadOnlySpan<byte> body,
        string? signature)
    {
        System.ArgumentNullException.ThrowIfNull(timestamp);
        System.ArgumentNullException.ThrowIfNull(deliveryId);

        // The separator would make the timestamp/id/body split ambiguous, so such ids are invalid.
        if (secret.IsEmpty
            || timestamp.Contains(SignedContentSeparator, System.StringComparison.Ordinal)
            || deliveryId.Contains(SignedContentSeparator, System.StringComparison.Ordinal)
            || !TryParseSignature(signature, out byte[]? provided))
        {
            return false;
        }

        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, secret);
        hmac.AppendData(Encoding.UTF8.GetBytes(timestamp + SignedContentSeparator + deliveryId + SignedContentSeparator));
        hmac.AppendData(body);
        byte[] expected = hmac.GetHashAndReset();

        return CryptographicOperations.FixedTimeEquals(expected, provided);
    }

    private static bool TryParseSignature(string? signature, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out byte[]? decoded)
    {
        decoded = null;
        if (string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        string text = signature.Trim();
        if (text.StartsWith(Prefix, System.StringComparison.OrdinalIgnoreCase))
        {
            text = text[Prefix.Length..];
        }

        byte[] buffer = new byte[HMACSHA256.HashSizeInBytes];
        if (!TryDecode(text, buffer))
        {
            return false;
        }

        decoded = buffer;
        return true;
    }

    private static bool TryDecode(string text, System.Span<byte> destination)
    {
        if (text.Length == HMACSHA256.HashSizeInBytes * 2
            && text.All(char.IsAsciiHexDigit))
        {
            System.Convert.FromHexString(text).CopyTo(destination);
            return true;
        }

        return System.Convert.TryFromBase64String(text, destination, out int baseWritten)
            && baseWritten == destination.Length;
    }
}
