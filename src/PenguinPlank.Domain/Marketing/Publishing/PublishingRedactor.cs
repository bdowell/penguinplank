using System.Text.RegularExpressions;

namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Pure function producing text that is safe for audit, log, exception and diagnostic output
/// (requirements 3.9, 3.10, 4.6 and 4.7). It extends the behavior of the sync error redactor:
/// it reduces URLs to scheme and host, removes credential key/value pairs, removes bearer values,
/// removes strings that start <c>EAA</c> or <c>IG</c> followed by 20 or more characters, removes
/// email addresses and long opaque strings, and bounds the length.
/// <para>
/// Credential names (matched case-insensitively, also as the tail or head of a compound name such
/// as <c>x-api-key</c> or <c>session_id</c>): anything containing <c>token</c>, <c>secret</c>,
/// <c>password</c>, <c>passwd</c>, <c>api key</c>, <c>credential</c>, <c>signature</c>, <c>proof</c>
/// or <c>authorization</c>; and the whole names <c>code</c>, <c>sig</c>, <c>sid</c>, <c>key</c>,
/// <c>apikey</c>, <c>pwd</c>, <c>pass</c>, <c>passphrase</c>, <c>session</c>, <c>sessionid</c> and <c>auth</c>.
/// The short words match only as a whole name (or a compound joined by <c>_</c> or <c>-</c>, or a
/// camelCase compound whose short word starts with a capital letter, such as <c>authKey</c> or
/// <c>userSession</c>), so <c>error_code=190</c>, <c>monkey=1</c>, <c>keyboard=1</c> and
/// <c>author=x</c> are kept.
/// </para>
/// <para>
/// Error code rule: the name <c>code</c> followed by <c>:</c> (JSON member or "code: 4") and a plain integer
/// of one to five digits is a platform error number, not a credential, and is kept (<c>"code":190</c>,
/// <c>"code":"190"</c>). Every other <c>code</c> is removed: any <c>code=</c> or <c>code%3D</c> (the OAuth
/// authorization-code form in a URL query, even when numeric), and a <c>:</c> value that is not a short plain
/// integer (alphanumeric, longer than five digits, or digits followed by letters).
/// </para>
/// <para>
/// Value rule: after a credential name, an optional closing quote (plain or backslash-escaped), spaces
/// or tabs, a separator (<c>:</c>, <c>=</c>, <c>%3A</c> or <c>%3D</c>) and spaces or tabs, the value is
/// removed. A quoted value (<c>"..."</c>, <c>\"...\"</c> or <c>'...'</c>) is removed up to its closing
/// quote, honoring backslash escapes; an escaped-quote value ends at its own closing escaped quote on the same
/// line (never at a later one). An unquoted value is removed up to the end of the line or the next
/// delimiter (<c>&amp;</c>, <c>%26</c>, a quote, <c>}</c>, or a <c>,</c> or <c>;</c> that is followed by
/// whitespace, a delimiter or the end), so a multi-word value such as <c>refresh_token: a b</c> is removed
/// whole, and <c>password=a,b</c> and <c>password=a;b</c> are removed whole, while
/// <c>token=abc, next</c> keeps <c>next</c>. A JSON array value (<c>["a","b"]</c>) is removed through
/// its closing bracket (an unterminated array through the end of the line; a <c>]</c> inside an element ends it
/// early). An <c>Authorization: Digest</c>, <c>OAuth</c> or <c>Hawk</c> header is removed to the end of the line
/// because its parameters are quoted and comma separated. The XML form <c>&lt;password&gt;x&lt;/password&gt;</c>
/// keeps the tags and removes the text.
/// The prose form <c>password is x</c> (also <c>passphrase</c>, <c>passwd</c>, <c>pwd</c>, <c>secret</c>,
/// <c>api key</c>; <c>is</c> or <c>was</c>) removes the one value word after it.
/// </para>
/// <para>
/// Accepted limit (safety over diagnostics): a credential name followed by <c>:</c> or <c>=</c> and prose is
/// removed to the end of the line. <c>Error validating access token: Session has expired</c> becomes
/// <c>Error validating access token=[redacted]</c>, <c>Invalid key: page 123</c> loses <c>page 123</c>, and
/// <c>key=value pairs expected</c> loses everything after <c>key=</c>. No heuristic can tell that prose from the
/// multi-word secret <c>refresh_token: a b</c> or a pass phrase of ordinary words, so none is attempted. Also
/// accepted: a comma or semicolon glued to the next word (<c>token=abc,user=bob</c>) is part of the value.
/// </para>
/// <para>
/// Safety: the input is bounded before any pattern runs (see <see cref="MaximumInputLength"/>), the
/// patterns use bounded quantifiers, atomic groups and boundary look-behinds so matching is linear, and
/// a <see cref="RegexMatchTimeoutException"/> yields <see cref="RedactionFailedMessage"/> rather than the
/// raw text. The method never throws for any string input.
/// </para>
/// </summary>
public static partial class PublishingRedactor
{
    /// <summary>The maximum length of a redacted message.</summary>
    public const int MaximumLength = 2000;

    /// <summary>The longest input prefix examined; longer input is cut (at a word boundary when one is near) before matching.</summary>
    public const int MaximumInputLength = 4 * MaximumLength;

    /// <summary>The text substituted for removed content.</summary>
    public const string RedactionMarker = "[redacted]";

    /// <summary>The text returned when no detail is supplied.</summary>
    public const string UnknownError = "Unknown error.";

    /// <summary>The fixed text returned when redaction itself cannot complete; it never contains the raw text.</summary>
    public const string RedactionFailedMessage = "Error details withheld because they could not be safely redacted.";

    private const int RegexTimeoutMilliseconds = 250;

    // When the input is cut, the trailing partial token is dropped if whitespace occurs within this many characters.
    private const int PartialTokenWindow = 256;

    private const string NameBoundary = @"(?<![A-Za-z0-9_\-])";

    // Names that are credentials wherever they appear (no error-number exception).
    private const string CompoundNameAlternatives =
        @"[A-Za-z0-9_\-]{0,60}?(?:token|secret|password|passwd|api[_\-]?key|credential|signature|proof|authorization)[A-Za-z0-9_\-]{0,60}"
        + @"|(?:[A-Za-z0-9]{1,30}[_\-]){0,5}(?:apikey|key|pwd|passphrase|pass|sessionid|session|auth|sid)(?:[_\-][A-Za-z0-9]{1,30}){0,5}"
        + @"|[A-Za-z0-9]{1,30}(?-i:Key|Auth|Pwd|Pass|Sid|Session)(?:[_\-][A-Za-z0-9]{1,30}){0,5}";

    // "code" is a credential (OAuth code) except as ":" followed by a plain integer of one to five digits (an error number).
    private const string CodeName =
        @"code(?!(?:\\?[""']|%22)?[ \t]{0,20}(?::|%3[Aa])[ \t]{0,20}(?:\\?[""'])?[0-9]{1,5}(?![A-Za-z0-9_\-+/=.~]))";

    private const string CredentialName = @"(?<name>" + CompoundNameAlternatives + "|" + CodeName + "|sig)";

    // Optional closing quote of the name (plain, backslash-escaped or percent-encoded), then the separator.
    private const string Separator =
        @"(?:\\?[""']|%22)?[ \t]{0,20}(?:[:=]|%3[AaDd])[ \t]{0,20}";

    private const string CredentialValue =
        @"(?:\[redacted\]"
        + @"|""(?>[^""\\]+|\\[\s\S])*"""
        + @"|\\""(?>[^\\\r\n]+|\\(?!""))*\\"""
        + @"|'(?>[^'\\]+|\\[\s\S])*'"
        + @"|\[[^\]\r\n]*\]?"
        + @"|(?:\\?[""'])?(?:(?!%26)(?:[^\r\n&,;""'}]|[,;](?=[^\s&""'}])))+)";

    /// <summary>Redacts raw text that may carry credentials, URLs or personal data.</summary>
    /// <param name="rawText">The raw text, such as an exception message or a platform body.</param>
    /// <returns>
    /// A non-empty redacted string of at most <see cref="MaximumLength"/> characters. Never throws; if a
    /// pattern times out the fixed <see cref="RedactionFailedMessage"/> is returned.
    /// </returns>
    public static string Redact(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return UnknownError;
        }

        try
        {
            string redacted = BoundInput(rawText);
            redacted = UrlPattern().Replace(redacted, ReduceUrl);
            redacted = CookieHeaderPattern().Replace(redacted, "${name}: " + RedactionMarker);
            redacted = SchemeWithParametersHeaderPattern().Replace(redacted, "${name}=" + RedactionMarker);
            redacted = XmlCredentialElementPattern().Replace(redacted, "${open}" + RedactionMarker);
            redacted = BearerPattern().Replace(redacted, "Bearer " + RedactionMarker);
            redacted = CredentialPairPattern().Replace(redacted, "${name}=" + RedactionMarker);
            redacted = ProsePasswordPattern().Replace(redacted, "${name}=" + RedactionMarker);
            redacted = PlatformTokenPattern().Replace(redacted, RedactionMarker);
            redacted = EmailPattern().Replace(redacted, RedactionMarker);
            redacted = OpaqueStringPattern().Replace(redacted, RedactionMarker);
            redacted = Truncate(redacted.Trim());

            return redacted.Length == 0 ? UnknownError : redacted;
        }
        catch (RegexMatchTimeoutException)
        {
            return RedactionFailedMessage;
        }
    }

    /// <summary>Cuts the input to <see cref="MaximumInputLength"/> before matching, dropping a trailing partial token.</summary>
    private static string BoundInput(string rawText)
    {
        if (rawText.Length <= MaximumInputLength)
        {
            return rawText;
        }

        int end = MaximumInputLength;
        if (char.IsHighSurrogate(rawText[end - 1]))
        {
            end--;
        }

        if (!char.IsWhiteSpace(rawText[end]))
        {
            for (int index = end - 1; index >= end - PartialTokenWindow; index--)
            {
                if (char.IsWhiteSpace(rawText[index]))
                {
                    end = index;
                    break;
                }
            }
        }

        return rawText[..end];
    }

    /// <summary>Truncates already-redacted text without splitting a surrogate pair or leaving part of the marker.</summary>
    private static string Truncate(string redacted)
    {
        if (redacted.Length <= MaximumLength)
        {
            return redacted;
        }

        int end = MaximumLength;
        if (char.IsHighSurrogate(redacted[end - 1]))
        {
            end--;
        }

        int open = redacted.LastIndexOf('[', end - 1);
        if (open >= 0
            && end - open < RedactionMarker.Length
            && redacted.AsSpan(open, end - open).SequenceEqual(RedactionMarker.AsSpan(0, end - open)))
        {
            end = open;
        }

        return redacted[..end];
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
        @"(?<![A-Za-z0-9+.\-])(?<scheme>[A-Za-z][A-Za-z0-9+.\-]{0,30})://(?<authority>[^\s/?#""'<>\\]*)[^\s""'<>]*",
        RegexOptions.CultureInvariant,
        RegexTimeoutMilliseconds)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(
        @"\b(?<name>(?:set-)?cookie)[""']?\s*:\s*[^\r\n]*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMilliseconds)]
    private static partial Regex CookieHeaderPattern();

    [GeneratedRegex(
        @"\b(?<name>authorization)[ \t]{0,20}:[ \t]{0,20}(?:digest|oauth|hawk)[ \t][^\r\n]*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMilliseconds)]
    private static partial Regex SchemeWithParametersHeaderPattern();

    [GeneratedRegex(
        @"(?<open><(?<name>" + CompoundNameAlternatives + @")(?:[ \t][^<>\r\n]{0,200})?>)[^<]{1,1000}(?=</)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMilliseconds)]
    private static partial Regex XmlCredentialElementPattern();

    // The value excludes a backslash so the escape character of an escaped-JSON value (\"Bearer x\") is kept.
    [GeneratedRegex(@"\bBearer\s+[^\s,;""'\\]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
    private static partial Regex BearerPattern();

    [GeneratedRegex(
        NameBoundary + CredentialName + Separator + CredentialValue,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMilliseconds)]
    private static partial Regex CredentialPairPattern();

    [GeneratedRegex(
        NameBoundary
        + @"(?<name>password|passphrase|passwd|pwd|secret|api[ _\-]?key)[ \t]{1,5}(?:is|was)[ \t]{1,5}"
        + @"(?:""[^""\r\n]{0,500}""|'[^'\r\n]{0,500}'|[^\s,;&""']{1,500})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeoutMilliseconds)]
    private static partial Regex ProsePasswordPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:EAA|IG)[A-Za-z0-9_\-]{20,}", RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
    private static partial Regex PlatformTokenPattern();

    [GeneratedRegex(
        @"(?<![\w.+-])[\w.+-]{1,200}@[\w-]{1,63}(?:\.[\w-]{1,63}){1,10}",
        RegexOptions.CultureInvariant,
        RegexTimeoutMilliseconds)]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"[A-Za-z0-9_\-+/=]{32,}", RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
    private static partial Regex OpaqueStringPattern();
}
