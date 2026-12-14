using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 6: Redaction removes every planted secret**
/// <para>
/// For any text that embeds, at arbitrary positions, a bearer value, an access_token, input_token, fb_exchange_token,
/// client_secret or code pair, a string beginning EAA or IG of 20 or more characters, or a long opaque string, the
/// redacted output contains none of the embedded secret values, is at most the maximum length, and is non-empty.
/// Every secret here is a generated fake, token-shaped string; no real credential is used.
/// </para>
/// Validates: Requirements 3.9, 3.10, 4.2, 4.6, 11.11, 15.11, 18.4
/// </summary>
public sealed class RedactionPropertyTests
{
    private const int Iterations = 200;
    private const string UpperAlphanumeric = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
    private const string Alphanumeric = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    private static readonly string[] s_credentialNames =
    {
        "access_token",
        "input_token",
        "fb_exchange_token",
        "client_secret",
        "code",
    };

    // Lowercase filler words that contain no credential keyword, separator or marker text.
    private static readonly Gen<string> s_genWord = Gen.OneOfConst(
        "the", "request", "failed", "retry", "later", "photo", "upload", "was", "rejected", "while", "publishing");

    // A fake value always starts with FAKE and uses upper-case letters and digits, so it cannot occur in filler or marker text.
    private static readonly Gen<string> s_genFakeValue =
        Gen.String[Gen.Char[UpperAlphanumeric], 6, 30].Select(tail => "FAKE" + tail);

    private static readonly Gen<(string Segment, string Secret)> s_genBearer =
        Gen.Select(Gen.OneOfConst("Bearer", "bearer", "BEARER"), s_genFakeValue)
            .Select(pair => ($"{pair.Item1} {pair.Item2}", pair.Item2));

    private static readonly Gen<(string Segment, string Secret)> s_genCredentialPair =
        Gen.Select(Gen.OneOfConst(s_credentialNames), Gen.OneOfConst("=", ": "), s_genFakeValue)
            .Select(triple => ($"{triple.Item1}{triple.Item2}{triple.Item3}", triple.Item3));

    private static readonly Gen<(string Segment, string Secret)> s_genPlatformToken =
        Gen.Select(Gen.OneOfConst("EAA", "IG"), Gen.String[Gen.Char[Alphanumeric], 20, 60])
            .Select(pair => ($"{pair.Item1}{pair.Item2}", $"{pair.Item1}{pair.Item2}"));

    private static readonly Gen<(string Segment, string Secret)> s_genOpaque =
        Gen.String[Gen.Char[Alphanumeric], 32, 100].Select(value => (value, value));

    private static readonly Gen<(string Segment, string Secret)> s_genSecret = Gen.Frequency(
        (1, s_genBearer),
        (1, s_genCredentialPair),
        (1, s_genPlatformToken),
        (1, s_genOpaque));

    private static readonly Gen<(string[] Words, (string Segment, string Secret) Planted)> s_genPlantedPart =
        Gen.Select(s_genWord.List[0, 40], s_genSecret)
            .Select(pair => (pair.Item1.ToArray(), pair.Item2));

    [Fact]
    public void Redact_AnyPlantedSecrets_OutputHasNoSecretAndIsNonEmptyAndBounded()
    {
        Gen.Select(s_genPlantedPart.List[1, 5], s_genWord.List[0, 400]).Sample(
            sample =>
            {
                (List<(string[] Words, (string Segment, string Secret) Planted)> parts, List<string> trailingWords) = sample;
                var pieces = new List<string>();
                foreach ((string[] words, (string segment, string _)) in parts)
                {
                    pieces.AddRange(words);
                    pieces.Add(segment);
                }

                pieces.AddRange(trailingWords);
                string raw = string.Join(' ', pieces);

                string redacted = PublishingRedactor.Redact(raw);

                Assert.False(string.IsNullOrEmpty(redacted));
                Assert.True(redacted.Length <= PublishingRedactor.MaximumLength);
                foreach ((string[] _, (string _, string secret)) in parts)
                {
                    Assert.DoesNotContain(secret, redacted, StringComparison.Ordinal);
                }
            },
            iter: Iterations);
    }
}
