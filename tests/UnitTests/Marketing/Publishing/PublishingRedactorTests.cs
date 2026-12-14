using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="PublishingRedactor"/>. Every credential here is a fake, token-shaped string.</summary>
public sealed class PublishingRedactorTests
{
    private const string FakeFacebookToken = "EAAFAKE0123456789abcdefghijklmnop";
    private const string FakeInstagramToken = "IGFAKE0123456789abcdefghijklmnop";
    private const string FakeSecret = "fake-app-secret-0123456789";
    private const string FakeCode = "FAKEAUTHCODE123";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Redact_NoText_ReturnsUnknownError(string? raw)
    {
        Assert.Equal(PublishingRedactor.UnknownError, PublishingRedactor.Redact(raw));
    }

    [Fact]
    public void Redact_PlainMessage_IsUnchanged()
    {
        const string message = "The photo could not be published.";

        Assert.Equal(message, PublishingRedactor.Redact(message));
    }

    [Theory]
    [InlineData("access_token")]
    [InlineData("input_token")]
    [InlineData("fb_exchange_token")]
    [InlineData("client_secret")]
    [InlineData("code")]
    [InlineData("appsecret_proof")]
    public void Redact_QueryStringCredentialWithoutScheme_RemovesValueOnly(string name)
    {
        string result = PublishingRedactor.Redact($"graph/me?{name}={FakeSecret}&fields=id");

        Assert.DoesNotContain(FakeSecret, result, StringComparison.Ordinal);
        Assert.Contains($"{name}={PublishingRedactor.RedactionMarker}", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_CredentialPairWithColon_RemovesValue()
    {
        string result = PublishingRedactor.Redact($"client_secret: {FakeSecret}\nwas rejected");

        Assert.DoesNotContain(FakeSecret, result, StringComparison.Ordinal);
        Assert.Contains("was rejected", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_JsonCredentialMembers_RemovesQuotedValues()
    {
        string result = PublishingRedactor.Redact(
            $"{{\"access_token\":\"{FakeSecret} with space\",\"code\":\"{FakeCode}\",\"message\":\"bad\"}}");

        Assert.DoesNotContain(FakeSecret, result, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeCode, result, StringComparison.Ordinal);
        Assert.Contains("\"message\"", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_ErrorCodeName_IsNotTreatedAsCodeCredential()
    {
        string result = PublishingRedactor.Redact("error_code=190 returned");

        Assert.Equal("error_code=190 returned", result);
    }

    [Theory]
    [InlineData("Bearer")]
    [InlineData("bearer")]
    [InlineData("BEARER")]
    public void Redact_BearerValue_IsRemoved(string scheme)
    {
        string result = PublishingRedactor.Redact($"Request failed with {scheme} {FakeSecret} attached");

        Assert.DoesNotContain(FakeSecret, result, StringComparison.Ordinal);
        Assert.Contains("attached", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Authorization: Bearer ")]
    [InlineData("authorization=Basic ")]
    [InlineData("Authorization: ")]
    [InlineData("\"Authorization\": ")]
    public void Redact_AuthorizationHeader_IsRemoved(string prefix)
    {
        string result = PublishingRedactor.Redact(prefix + FakeSecret + "\nend");

        Assert.DoesNotContain(FakeSecret, result, StringComparison.Ordinal);
        Assert.Contains("end", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_CookieHeaders_AreRemovedToEndOfLine()
    {
        string result = PublishingRedactor.Redact($"Set-Cookie: sid={FakeSecret}; Path=/\nnext line");

        Assert.DoesNotContain(FakeSecret, result, StringComparison.Ordinal);
        Assert.Contains("next line", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_ShortSignatureHeader_RemovesValue()
    {
        string result = PublishingRedactor.Redact($"X-Hub-Signature-256: sha256={FakeSecret}");

        Assert.DoesNotContain(FakeSecret, result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FakeFacebookToken)]
    [InlineData(FakeInstagramToken)]
    public void Redact_PlatformTokenPrefix_IsRemovedWithoutCredentialKey(string token)
    {
        string result = PublishingRedactor.Redact($"Invalid OAuth token {token}, please retry");

        Assert.DoesNotContain(token, result, StringComparison.Ordinal);
        Assert.DoesNotContain(token[..8], result, StringComparison.Ordinal);
        Assert.Contains("please retry", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_PlatformPrefixWithTwentyCharacters_IsRemoved()
    {
        string token = "EAA" + new string('a', 20);

        Assert.DoesNotContain(token, PublishingRedactor.Redact($"saw {token} here"), StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_PlatformPrefixWithNineteenCharacters_IsKept()
    {
        string shortValue = "EAA" + new string('a', 19);

        Assert.Contains(shortValue, PublishingRedactor.Redact($"saw {shortValue} here"), StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_LongOpaqueString_IsRemoved()
    {
        string opaque = "Zm9vYmFyYmF6cXV4MDEyMzQ1Njc4OWFiY2RlZg==";

        string result = PublishingRedactor.Redact($"value {opaque} seen");

        Assert.DoesNotContain(opaque, result, StringComparison.Ordinal);
        Assert.Contains("seen", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_ThirtyOneCharacterString_IsKept()
    {
        string value = new('a', 31);

        Assert.Contains(value, PublishingRedactor.Redact($"x {value} y"), StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_Url_IsReducedToSchemeAndHost()
    {
        string result = PublishingRedactor.Redact(
            $"GET https://graph.facebook.com/v19.0/1234/photos?access_token={FakeFacebookToken}&caption=hello#frag failed");

        Assert.Equal("GET https://graph.facebook.com failed", result);
    }

    [Fact]
    public void Redact_UrlWithUserInfoAndPort_DropsUserInfoPathAndPort()
    {
        string result = PublishingRedactor.Redact($"see http://user:{FakeSecret}@example.com:8443/a/b?c=d now");

        Assert.Equal("see http://example.com now", result);
    }

    [Fact]
    public void Redact_SignedMediaUrl_RemovesSignedPathAndQuery()
    {
        string result = PublishingRedactor.Redact(
            $"fetch https://media.example.com/delivery/{FakeSecret}?sig={FakeSecret}&expires=1 failed");

        Assert.DoesNotContain(FakeSecret, result, StringComparison.Ordinal);
        Assert.Contains("https://media.example.com", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_EmailAddress_IsRemoved()
    {
        string result = PublishingRedactor.Redact("owner fake.person@example.org rejected");

        Assert.DoesNotContain("fake.person", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_ExceptionMessageCarryingSeveralCredentials_RemovesAll()
    {
        var exception = new InvalidOperationException(
            $"POST https://graph.facebook.com/oauth/access_token?client_secret={FakeSecret}&code={FakeCode} "
            + $"failed; Authorization: Bearer {FakeFacebookToken}; token {FakeInstagramToken}");

        string result = PublishingRedactor.Redact(exception.ToString());

        Assert.DoesNotContain(FakeSecret, result, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeCode, result, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeFacebookToken, result, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeInstagramToken, result, StringComparison.Ordinal);
        Assert.DoesNotContain("?", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_VeryLongText_IsBoundedToMaximumLength()
    {
        string result = PublishingRedactor.Redact(string.Join(' ', Enumerable.Repeat("word", 2000)));

        Assert.Equal(PublishingRedactor.MaximumLength, result.Length);
    }

    [Fact]
    public void Redact_AlreadyRedactedText_IsStable()
    {
        string once = PublishingRedactor.Redact($"https://h.example.com/p?access_token={FakeSecret} Bearer {FakeSecret}");

        Assert.Equal(once, PublishingRedactor.Redact(once));
    }

    [Theory]
    [InlineData("{\"authorization\":\"Basic dXNlcjpwYXNz\"}")]
    [InlineData("{\"Authorization\": \"Token abc123fake\"}")]
    [InlineData("{\"AUTHORIZATION\" : \"Negotiate abc123fake\"}")]
    [InlineData("{\\\"authorization\\\":\\\"Digest abc123fake\\\"}")]
    [InlineData("Authorization: Hmac abc123fake")]
    [InlineData("Proxy-Authorization: Basic abc123fake")]
    public void Redact_AuthorizationWithAnyScheme_RemovesCredentialParts(string raw)
    {
        string result = PublishingRedactor.Redact(raw);

        Assert.DoesNotContain("abc123fake", result, StringComparison.Ordinal);
        Assert.DoesNotContain("dXNlcjpwYXNz", result, StringComparison.Ordinal);
        Assert.Contains(PublishingRedactor.RedactionMarker, result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\\\"access_token\\\":\\\"abcd1234\\\"}", "abcd1234")]
    [InlineData("{\\\"access_token\\\":\\\"abcd1234\\\",\\\"ok\\\":true}", "abcd1234")]
    [InlineData("access_token%3Dabcd1234", "abcd1234")]
    [InlineData("access_token%3Aabcd1234", "abcd1234")]
    [InlineData("x?access_token%3dabcd1234%26ok%3D1", "abcd1234")]
    [InlineData("access_token = abcd1234", "abcd1234")]
    [InlineData("access_token\t:\tabcd1234", "abcd1234")]
    [InlineData("{\"access_token\" : \"has \\\" quote tail\"}", "quote tail")]
    [InlineData("{\"access_token\":\"a\\\\\\\"b tail\"}", "tail")]
    [InlineData("{'access_token': 'has space tail'}", "tail")]
    public void Redact_EncodedOrSpacedCredentialPairs_LeavesNoTail(string raw, string secretPart)
    {
        string result = PublishingRedactor.Redact(raw);

        Assert.DoesNotContain(secretPart, result, StringComparison.Ordinal);
        Assert.Contains(PublishingRedactor.RedactionMarker, result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("key=abc123")]
    [InlineData("API_KEY=abc123")]
    [InlineData("apikey: abc123")]
    [InlineData("x-api-key: abc123")]
    [InlineData("pwd=abc123")]
    [InlineData("passphrase=abc123")]
    [InlineData("passwd=abc123")]
    [InlineData("session=abc123")]
    [InlineData("sessionid=abc123")]
    [InlineData("session_id=abc123")]
    [InlineData("sid=abc123")]
    [InlineData("auth=abc123")]
    [InlineData("private_key=abc123")]
    public void Redact_ExtendedCredentialNames_RemoveValue(string raw)
    {
        string result = PublishingRedactor.Redact(raw);

        Assert.DoesNotContain("abc123", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("password is abc123 today")]
    [InlineData("The Password was abc123 today")]
    [InlineData("passphrase is \"abc123\" today")]
    [InlineData("api key is abc123 today")]
    public void Redact_ProsePasswordForm_RemovesValueOnly(string raw)
    {
        string result = PublishingRedactor.Redact(raw);

        Assert.DoesNotContain("abc123", result, StringComparison.Ordinal);
        Assert.Contains("today", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("error_code=190 returned")]
    [InlineData("monkey=banana in the keyboard")]
    [InlineData("keyboard=qwerty")]
    [InlineData("author=fake.name")]
    [InlineData("hockey: great sessions today")]
    [InlineData("the key to success")]
    [InlineData("Authentication failed for the account")]
    public void Redact_HarmlessWordsContainingCredentialFragments_AreKept(string raw)
    {
        Assert.Equal(raw, PublishingRedactor.Redact(raw));
    }

    [Fact]
    public void Redact_PasswordWordWithoutValueFollowingIs_RemovesOnlyTheNextWord()
    {
        // Accepted loss: the prose rule cannot tell a password from an ordinary word after "is".
        Assert.Equal("the password=[redacted]", PublishingRedactor.Redact("the password is required"));
    }

    [Fact]
    public void Redact_UnquotedMultiWordValueAfterColon_RemovesWholeValueToEndOfLine()
    {
        string result = PublishingRedactor.Redact("refresh_token: a b\nnext line");

        Assert.Equal("refresh_token=[redacted]\nnext line", result);
    }

    [Fact]
    public void Redact_UnquotedMultiWordValueAfterEquals_StopsAtDelimiter()
    {
        string result = PublishingRedactor.Redact("client_secret=a b c&fields=id");

        Assert.Equal("client_secret=[redacted]&fields=id", result);
    }

    [Fact]
    public void Redact_Alphanumeric200000Characters_DoesNotThrowAndIsBounded()
    {
        string raw = "access_token=PLANTEDONE " + new string('a', 200_000);

        string result = PublishingRedactor.Redact(raw);

        Assert.DoesNotContain("PLANTEDONE", result, StringComparison.Ordinal);
        Assert.NotEmpty(result);
        Assert.True(result.Length <= PublishingRedactor.MaximumLength);
    }

    [Fact]
    public void Redact_HundredThousandRepeatsOfDashedUnit_DoesNotThrowAndIsBounded()
    {
        string raw = "client_secret: PLANTEDTWO\n" + string.Concat(Enumerable.Repeat("a-", 100_000));

        string result = PublishingRedactor.Redact(raw);

        Assert.DoesNotContain("PLANTEDTWO", result, StringComparison.Ordinal);
        Assert.NotEmpty(result);
        Assert.True(result.Length <= PublishingRedactor.MaximumLength);
    }

    [Theory]
    [InlineData("word ")]
    [InlineData("a@b ")]
    [InlineData("token=x ")]
    [InlineData("https://h.example.com/p?q=1 ")]
    [InlineData("a-")]
    [InlineData("\"")]
    [InlineData("\\\"")]
    public void Redact_LargeRepeatedPattern_DoesNotThrow(string unit)
    {
        string raw = string.Concat(Enumerable.Repeat(unit, 40_000));

        string result = PublishingRedactor.Redact(raw);

        Assert.NotEmpty(result);
        Assert.True(result.Length <= PublishingRedactor.MaximumLength);
    }

    [Fact]
    public void Redact_SecretStraddlingInputBound_LeavesNoFragmentOfIt()
    {
        string raw = new string('x', PublishingRedactor.MaximumInputLength - 10) + " EAA" + new string('b', 40);

        string result = PublishingRedactor.Redact(raw);

        Assert.DoesNotContain("EAA", result, StringComparison.Ordinal);
        Assert.DoesNotContain("bbbb", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_TruncationInsideMarker_DoesNotLeaveBrokenMarker()
    {
        // Short words keep the text below the opaque-string threshold; a marker ends up across the length limit.
        string filler = string.Concat(Enumerable.Repeat("ab ", (PublishingRedactor.MaximumLength - 8) / 3));
        string raw = filler + "token=" + new string('z', 10) + " tail";

        string result = PublishingRedactor.Redact(raw);

        Assert.True(result.Length <= PublishingRedactor.MaximumLength);
        Assert.DoesNotContain("zz", result, StringComparison.Ordinal);
        int open = result.LastIndexOf('[');
        if (open >= 0)
        {
            Assert.True(
                result[open..].StartsWith(PublishingRedactor.RedactionMarker, StringComparison.Ordinal),
                "a partial marker was left at the end");
        }
    }

    [Fact]
    public void Redact_ChainedRedaction_IsStableForNewShapes()
    {
        string once = PublishingRedactor.Redact(
            "{\"authorization\":\"Basic abc123fake\"} access_token%3Dabcd1234 password is abc123 refresh_token: a b");

        Assert.Equal(once, PublishingRedactor.Redact(once));
    }

    [Fact]
    public void Redact_EscapedJsonBearerThenLaterQuotedSecret_RemovesBothWithoutLeakingTail()
    {
        string result = PublishingRedactor.Redact(
            "{\\\"authorization\\\":\\\"Bearer FK4ZRB\\\"} words here {\"sessionid\" : \"AAA \\\" TAILSECRET\"}");

        Assert.DoesNotContain("FK4ZRB", result, StringComparison.Ordinal);
        Assert.DoesNotContain("AAA", result, StringComparison.Ordinal);
        Assert.DoesNotContain("TAILSECRET", result, StringComparison.Ordinal);
        Assert.Contains("words here", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_EscapedJsonBearerFollowedByDiagnostics_KeepsDiagnostics()
    {
        string result = PublishingRedactor.Redact(
            "{\\\"authorization\\\":\\\"Bearer abc\\\"}\nHTTP status 400, reason: invalid image\n{\\\"detail\\\":\\\"ok\\\"}");

        Assert.DoesNotContain("abc", result, StringComparison.Ordinal);
        Assert.Contains("HTTP status 400, reason: invalid image", result, StringComparison.Ordinal);
        Assert.Contains("{\\\"detail\\\":\\\"ok\\\"}", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_EscapedJsonValueWithoutClosingQuoteOnItsLine_DoesNotReachNextLine()
    {
        string result = PublishingRedactor.Redact("{\\\"password\\\":\\\"abc12\nkept line \\\" end");

        Assert.DoesNotContain("abc12", result, StringComparison.Ordinal);
        Assert.Contains("kept line", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\"error\":{\"message\":\"x\",\"type\":\"OAuthException\",\"code\":190,\"error_subcode\":463}}", "\"code\":190")]
    [InlineData("OAuthException code: 4 (rate limit)", "code: 4 (rate limit)")]
    [InlineData("{\"code\":\"100\"}", "\"code\":\"100\"")]
    [InlineData("{\\\"code\\\":190}", "\\\"code\\\":190")]
    [InlineData("CODE: 12345 done", "CODE: 12345 done")]
    public void Redact_ErrorCodeColonWithPlainInteger_IsKept(string raw, string expected)
    {
        Assert.Contains(expected, PublishingRedactor.Redact(raw), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("code=190", "190")]
    [InlineData("?code=12345&state=s", "12345")]
    [InlineData("code%3D190", "190")]
    [InlineData("code: ab12cd34ef", "ab12cd34ef")]
    [InlineData("code: 123456", "123456")]
    [InlineData("code: 12ab", "12ab")]
    [InlineData("{\"code\":\"AQD8fake\"}", "AQD8fake")]
    public void Redact_OAuthCodeFormsOtherThanShortIntegerAfterColon_AreRemoved(string raw, string secretPart)
    {
        string result = PublishingRedactor.Redact(raw);

        Assert.DoesNotContain(secretPart, result, StringComparison.Ordinal);
        Assert.Contains(PublishingRedactor.RedactionMarker, result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_ErrorCodeFollowedByCredential_StillRemovesTheCredential()
    {
        string result = PublishingRedactor.Redact("code: 4 password=abc123 end");

        Assert.DoesNotContain("abc123", result, StringComparison.Ordinal);
        Assert.Contains("code: 4", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Error validating access token: Session has expired", "Error validating access token=[redacted]")]
    [InlineData("Invalid key: page 123", "Invalid key=[redacted]")]
    [InlineData("secret is required", "secret=[redacted]")]
    public void Redact_CredentialNameFollowedByProse_RemovesProseAsKnownAcceptedLimit(string raw, string expected)
    {
        // Documented limit (safety over diagnostics): prose cannot be told apart from a multi-word secret.
        Assert.Equal(expected, PublishingRedactor.Redact(raw));
    }

    [Theory]
    [InlineData("password=a,b", "password=[redacted]")]
    [InlineData("password=a;b", "password=[redacted]")]
    [InlineData("pwd=a,b;c d\nnext", "pwd=[redacted]\nnext")]
    [InlineData("password=a,b&x=1", "password=[redacted]&x=1")]
    [InlineData("password=a,b\"", "password=[redacted]\"")]
    [InlineData("secret=a;b}", "secret=[redacted]}")]
    public void Redact_UnquotedValueWithCommaOrSemicolonInside_RemovesWholeValue(string raw, string expected)
    {
        Assert.Equal(expected, PublishingRedactor.Redact(raw));
    }

    [Fact]
    public void Redact_UnquotedValueFollowedByCommaAndSpace_KeepsTextAfterComma()
    {
        Assert.Equal("token=[redacted], next", PublishingRedactor.Redact("token=abc, next"));
    }

    [Theory]
    [InlineData("authKey=abc123")]
    [InlineData("{\"authKey\":\"abc123\"}")]
    [InlineData("userSession: abc123")]
    [InlineData("pass=abc123")]
    [InlineData("PASS=abc123")]
    [InlineData("<password>abc123</password>")]
    [InlineData("<Password id=\"p\">abc123</Password>")]
    [InlineData("<access_token>abc123</access_token>")]
    [InlineData("{\"tokens\":[\"abc123\",\"abc123def\"]}")]
    [InlineData("{\"tokens\": [ \"abc123\" , 'abc123x' ], \"ok\": true}")]
    [InlineData("{\\\"tokens\\\":[\\\"abc123\\\",\\\"abc123def\\\"]}")]
    [InlineData("tokens=[abc123, abc123def")]
    [InlineData("Authorization: Digest username=\"bob\", response=\"abc123\"")]
    [InlineData("authorization: digest username=\"abc123\", realm=\"r\", nonce=\"n\"")]
    [InlineData("Authorization: OAuth oauth_nonce=\"n\", oauth_token=\"abc123\"")]
    public void Redact_AdditionalCredentialShapes_RemoveSecret(string raw)
    {
        string result = PublishingRedactor.Redact(raw);

        Assert.DoesNotContain("abc123", result, StringComparison.Ordinal);
        Assert.Contains(PublishingRedactor.RedactionMarker, result, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_JsonArrayValue_KeepsFollowingMembersAndStructure()
    {
        Assert.Equal(
            "{\"tokens=[redacted],\"ok\":true}",
            PublishingRedactor.Redact("{\"tokens\":[\"abc\",\"def\"],\"ok\":true}"));
    }

    [Fact]
    public void Redact_XmlPasswordElement_KeepsTagsAndSurroundingText()
    {
        Assert.Equal(
            "a <password>[redacted]</password> b",
            PublishingRedactor.Redact("a <password>x1</password> b"));
    }

    [Theory]
    [InlineData("<code>190</code>")]
    [InlineData("<keyboard>x</keyboard>")]
    public void Redact_XmlElementWithNonCredentialName_IsKept(string raw)
    {
        Assert.Equal(raw, PublishingRedactor.Redact(raw));
    }

    [Fact]
    public void Redact_ManyUnterminatedArrayAndElementStarts_DoesNotThrowAndIsBounded()
    {
        string raw = string.Concat(Enumerable.Repeat("token=[\"a ", 5_000)) + string.Concat(Enumerable.Repeat("<token>a", 5_000));

        string result = PublishingRedactor.Redact(raw);

        Assert.NotEmpty(result);
        Assert.True(result.Length <= PublishingRedactor.MaximumLength);
    }
}
