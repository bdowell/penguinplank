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
        string result = PublishingRedactor.Redact($"client_secret: {FakeSecret} was rejected");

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
        string result = PublishingRedactor.Redact(prefix + FakeSecret + " end");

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
}
