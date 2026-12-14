using System.Text.RegularExpressions;

namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Pure function producing text that is safe for audit, log, exception and diagnostic output
/// (requirements 3.9, 3.10, 4.6 and 4.7). It extends the behavior of the sync error redactor:
/// it reduces URLs to scheme and host, removes authorization headers and bearer values, removes
/// credential key/value pairs (including <c>access_token</c>, <c>input_token</c>,
/// <c>fb_exchange_token</c>, <c>client_secret</c> and <c>code</c>), removes strings that start
/// <c>EAA</c> or <c>IG</c> followed by 20 or more characters, removes email addresses and long
/// opaque strings, and bounds the length.
/// </summary>
public static partial class PublishingRedactor
{
    /// <summary>The maximum length of a redacted message.</summary>
    public const int MaximumLength = 2000;

    /// <summary>The text substituted for removed content.</summary>
    public const string RedactionMarker = "[redacted]";

    /// <summary>The text returned when no detail is supplied.</summary>
    public const string UnknownError = "Unknown error.";

    private const int RegexTimeoutMilliseconds = 250;

    /// <summary>Redacts raw text that may carry credentials, URLs or personal data.</summary>
    /// <param name="rawText">The raw text, such as an exception message or a platform body.</param>
    /// <returns>A non-empty redacted string of at most <see cref="MaximumLength"/> characters.</returns>
    public static string Redact(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return UnknownError;
        }

        string redacted = UrlPattern().Replace(rawText, ReduceUrl);
        redacted = AuthorizationHeaderPattern().Replace(redacted, "Authorization: " + RedactionMarker);
        redacted = CookieHeaderPattern().Replace(redacted, "${name}: " + RedactionMarker);
        redacted = BearerPattern().Replace(redacted, "Bearer " + RedactionMarker);
        redacted = CredentialPairPattern().Replace(redacted, "${name}=" + RedactionMarker);
        redacted = PlatformTokenPattern().Replace(redacted, RedactionMarker);
        redacted = EmailPattern().Replace(redacted, RedactionMarker);
        redacted = OpaqueStringPattern().Replace(redacted, RedactionMarker);
        redacted = redacted.Trim();

        return redacted.Length <= MaximumLength ? redacted : redacted[..MaximumLength];
    }

    /// <summary>Reduces a matched URL to its scheme and host, dropping user info, port, path, query and fragment.</summary>
    private static string ReduceUrl(Match match)
    {
        string authority = match.Groups["authority"].Value;
        int userInfoEnd = authority.LastIndexOf('@');
        string hostAndPort = userInfoEnd >= 0 ? authority[(userInfoEnd + 1)..] : authority;

        int portStart = hostAndPort.LastIndexOf(':');
        string host = portStart > 0 && !hostAndPort.EndsWith(']') ? hostAndPort[..portStart] : hostAndPort;

        return match.Groups["scheme"].Value + "://" + host;
    }

    [GeneratedRegex(
        @"(?<scheme>[A-Za-z][A-Za-z0-9+.\-]*)://(?<authority>[^\s/?#""'<>\\]*)[^\s""'<>]*",
        RegexOptions.CultureInvariant,
        RegexTimeoutMilliseconds)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(
        @"\bauthorization[""']?\s*[:=]\s*(?:(?:bearer|basic|token|digest)\s+)?[^\s&,;""']+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMilliseconds)]
    private static partial Regex AuthorizationHeaderPattern();

    [GeneratedRegex(
        @"\b(?<name>(?:set-)?cookie)[""']?\s*:\s*[^\r\n]*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMilliseconds)]
    private static partial Regex CookieHeaderPattern();

    [GeneratedRegex(@"\bBearer\s+[^\s,;""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
    private static partial Regex BearerPattern();

    [GeneratedRegex(
        @"\b(?<name>[A-Za-z0-9_\-]*(?:token|secret|password|passwd|api[_\-]?key|credential|signature|proof)[A-Za-z0-9_\-]*|code|sig)[""']?\s*[:=]\s*(?:""[^""]*""|'[^']*'|[^\s&,;""']+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMilliseconds)]
    private static partial Regex CredentialPairPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:EAA|IG)[A-Za-z0-9_\-]{20,}", RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
    private static partial Regex PlatformTokenPattern();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+", RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"[A-Za-z0-9_\-+/=]{32,}", RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
    private static partial Regex OpaqueStringPattern();
}
