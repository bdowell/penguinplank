using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 6: Redaction removes every planted secret**
/// <para>
/// For any text that embeds, at arbitrary positions, a bearer value, a credential pair, an authorization header,
/// a prose password, a string beginning EAA or IG of 20 or more characters, or a long opaque string, the
/// redacted output contains none of the embedded secret values, is at most the maximum length, and is non-empty.
/// The credential pairs are generated in several surface forms rather than only the forms the patterns were written
/// for: bare, JSON-quoted, escaped-JSON, single-quoted, percent-encoded separators, spaces around the separator,
/// quoted values with an escaped quote, multi-word unquoted values, upper/mixed-case names, short tokens
/// (4 to 12 characters), values with punctuation, and multi-line input. A second property checks that
/// harmless text containing credential-like fragments is left unchanged.
/// Every secret here is a generated fake, token-shaped string; no real credential is used.
/// </para>
/// Validates: Requirements 3.9, 3.10, 4.2, 4.6, 11.11, 15.11, 18.4
/// </summary>
public sealed class RedactionPropertyTests
{
    private const int Iterations = 200;

    private const string UpperAlphanumeric = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
    private const string Alphanumeric = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    // Punctuation that is not a value delimiter for unquoted values (no whitespace, quote, comma, semicolon, ampersand, brace or percent).
    private const string ValuePunctuation = ".:/+-_!@#$^*()~";

    private static readonly string[] s_credentialNames =
    {
        "access_token",
        "input_token",
        "fb_exchange_token",
        "client_secret",
        "code",
        "appsecret_proof",
        "refresh_token",
        "key",
        "api_key",
        "apikey",
        "x-api-key",
        "pwd",
        "passphrase",
        "password",
        "session",
        "sessionid",
        "session_id",
        "auth",
        "sid",
        "pass",
    };

    private static readonly string[] s_bareSeparators = { "=", ": ", " = ", " : ", "%3D", "%3A", "%3d" };
    private static readonly string[] s_jsonSeparators = { ":", ": ", " : ", " :" };
    private static readonly string[] s_authorizationSchemes = { "Basic", "Token", "Digest", "Negotiate", "Hmac", "Bearer", "Custom" };

    // Lowercase filler words that contain no credential keyword, separator or marker text.
    private static readonly Gen<string> s_genWord = Gen.OneOfConst(
        "the", "request", "failed", "retry", "later", "photo", "upload", "was", "rejected", "while", "publishing");

    // Harmless text with fragments that look like credential names but are not.
    private static readonly Gen<string> s_genHarmless = Gen.OneOfConst(
        "error_code=190",
        "error_subcode=2207",
        "monkey=banana",
        "keyboard=qwerty",
        "author=fake.name",
        "hockey:",
        "sessions",
        "key",
        "Authentication failed",
        "fbtrace_id=A1b2",
        "status=400",
        "type=OAuthException");

    // A fake value always starts with FAKE (long) or FK (short, 4 to 12 characters in total) and then uses upper-case
    // letters and digits, so it cannot occur in filler, a credential name or marker text.
    private static readonly Gen<string> s_genLongValue =
        Gen.String[Gen.Char[UpperAlphanumeric], 6, 30].Select(tail => "FAKE" + tail);

    private static readonly Gen<string> s_genShortValue =
        Gen.String[Gen.Char[UpperAlphanumeric], 2, 10].Select(tail => "FK" + tail);

    private static readonly Gen<string> s_genPunctuatedValue =
        Gen.Select(
            s_genLongValue,
            Gen.String[Gen.Char[ValuePunctuation], 1, 6],
            Gen.String[Gen.Char[UpperAlphanumeric], 1, 6],
            (head, punctuation, tail) => head + punctuation + tail);

    private static readonly Gen<string> s_genValue = Gen.Frequency(
        (3, s_genLongValue),
        (3, s_genShortValue),
        (2, s_genPunctuatedValue));

    private static readonly Gen<Secret> s_genBearer =
        Gen.Select(Gen.OneOfConst("Bearer", "bearer", "BEARER"), s_genLongValue)
            .Select(pair => new Secret($"{pair.Item1} {pair.Item2}", [pair.Item2]));

    private static readonly Gen<Secret> s_genCredentialPair =
        Gen.Select(
            Gen.OneOfConst(s_credentialNames),
            Gen.Int[0, 3],
            Gen.Int[0, 5],
            Gen.Int[0, 6],
            s_genValue,
            s_genValue,
            (name, casing, shape, separator, first, second) =>
                BuildCredentialPair(ApplyCasing(name, casing), shape, separator, first, second));

    private static readonly Gen<Secret> s_genAuthorization =
        Gen.Select(
            Gen.OneOfConst("Authorization", "AUTHORIZATION", "authorization", "Proxy-Authorization"),
            Gen.OneOfConst(s_authorizationSchemes),
            s_genValue,
            Gen.Int[0, 3],
            (header, scheme, value, form) => form switch
            {
                0 => new Secret($"{header}: {scheme} {value}", [value]),
                1 => new Secret($"{{\"{header}\":\"{scheme} {value}\"}}", [value]),
                2 => new Secret($"{{\"{header}\": \"{scheme} {value}\"}}", [value]),
                _ => new Secret($"{{\\\"{header}\\\":\\\"{scheme} {value}\\\"}}", [value]),
            });

    private static readonly Gen<Secret> s_genProsePassword =
        Gen.Select(
            Gen.OneOfConst("password", "Password", "passphrase", "pwd", "secret"),
            Gen.OneOfConst("is", "was"),
            s_genValue,
            (name, verb, value) => new Secret($"{name} {verb} {value}", [value]));

    private static readonly Gen<Secret> s_genPlatformToken =
        Gen.Select(Gen.OneOfConst("EAA", "IG"), Gen.String[Gen.Char[Alphanumeric], 20, 60])
            .Select(pair => new Secret($"{pair.Item1}{pair.Item2}", [$"{pair.Item1}{pair.Item2}"]));

    private static readonly Gen<Secret> s_genOpaque =
        Gen.String[Gen.Char[Alphanumeric], 32, 100].Select(value => new Secret(value, [value]));

    private static readonly Gen<Secret> s_genSecret = Gen.Frequency(
        (1, s_genBearer),
        (5, s_genCredentialPair),
        (2, s_genAuthorization),
        (1, s_genProsePassword),
        (1, s_genPlatformToken),
        (1, s_genOpaque));

    private static readonly Gen<(string[] Words, Secret Planted)> s_genPlantedPart =
        Gen.Select(s_genWord.List[0, 40], s_genSecret)
            .Select(pair => (pair.Item1.ToArray(), pair.Item2));

    [Fact]
    public void Redact_AnyPlantedSecrets_OutputHasNoSecretAndIsNonEmptyAndBounded()
    {
        Gen.Select(s_genPlantedPart.List[1, 5], s_genWord.List[0, 200], Gen.OneOfConst(" ", "\n", "\r\n")).Sample(
            sample =>
            {
                (List<(string[] Words, Secret Planted)> parts, List<string> trailingWords, string joiner) = sample;
                var pieces = new List<string>();
                foreach ((string[] words, Secret planted) in parts)
                {
                    pieces.AddRange(words);
                    pieces.Add(planted.Segment);
                }

                pieces.AddRange(trailingWords);
                string raw = string.Join(joiner, pieces);

                string redacted = PublishingRedactor.Redact(raw);

                Assert.False(string.IsNullOrEmpty(redacted));
                Assert.True(redacted.Length <= PublishingRedactor.MaximumLength);
                foreach ((string[] _, Secret planted) in parts)
                {
                    foreach (string secret in planted.Values)
                    {
                        Assert.DoesNotContain(secret, redacted, StringComparison.Ordinal);
                    }
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void Redact_HarmlessTextWithCredentialLikeFragments_IsUnchanged()
    {
        Gen.OneOf(s_genWord, s_genHarmless).List[1, 60].Sample(
            pieces =>
            {
                string raw = string.Join(' ', pieces);

                Assert.Equal(raw, PublishingRedactor.Redact(raw));
            },
            iter: Iterations);
    }

    private static string ApplyCasing(string name, int casing)
    {
        return casing switch
        {
            0 => name,
            1 => name.ToUpperInvariant(),
            2 => string.Concat(name.Select((ch, index) => index % 2 == 0 ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch))),
            _ => string.Concat(name.Select((ch, index) => index % 2 == 0 ? char.ToLowerInvariant(ch) : char.ToUpperInvariant(ch))),
        };
    }

    private static Secret BuildCredentialPair(string name, int shape, int separator, string first, string second)
    {
        string jsonSeparator = s_jsonSeparators[separator % s_jsonSeparators.Length];

        return shape switch
        {
            0 => new Secret($"{name}{s_bareSeparators[separator]}{first}", [first]),
            1 => new Secret($"{{\"{name}\"{jsonSeparator}\"{first}\", \"ok\": true}}", [first]),
            2 => new Secret($"{{\\\"{name}\\\"{jsonSeparator.Trim()}\\\"{first}\\\",\\\"ok\\\":true}}", [first]),
            3 => new Secret($"{{'{name}'{jsonSeparator}'{first} {second}', 'ok': true}}", [first, second]),
            4 => new Secret($"{{\"{name}\"{jsonSeparator}\"{first} \\\" {second}\"}}", [first, second]),
            _ => new Secret($"{name}{(separator % 2 == 0 ? ": " : "=")}{first} {second}", [first, second]),
        };
    }

    /// <summary>One planted piece of text and the secret values that must not survive redaction.</summary>
    private sealed record Secret(string Segment, string[] Values);
}
