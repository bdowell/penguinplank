using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using CsCheck;
using PenguinPlank.Application.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Tests that a <see cref="SecretToken"/> never prints, formats, displays or serializes its value.</summary>
public sealed class SecretTokenTests
{
    private const int Iterations = 1000;
    private const string FakeToken = "FAKE-META-USER-TOKEN-0123456789ABCDEF";

    [Fact]
    public void ToString_AnyToken_ReturnsRedactedMarker()
    {
        var token = new SecretToken(FakeToken);

        Assert.Equal("[redacted]", token.ToString());
        Assert.Equal("[redacted]", $"{token}");
        Assert.Equal("[redacted]", string.Format(CultureInfo.InvariantCulture, "{0}", token));
        Assert.Equal("[redacted]", string.Format(CultureInfo.InvariantCulture, "{0:X}", token));
    }

    [Fact]
    public void DebuggerDisplay_Attribute_ShowsRedactedAndNeverAMemberReference()
    {
        DebuggerDisplayAttribute attribute = Assert.IsType<DebuggerDisplayAttribute>(
            Attribute.GetCustomAttribute(typeof(SecretToken), typeof(DebuggerDisplayAttribute)));

        Assert.Equal("[redacted]", attribute.Value);
    }

    [Fact]
    public void Serialize_Token_ThrowsAndWritesNothing()
    {
        var token = new SecretToken(FakeToken);

        Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(token));
        Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(new { Value = token }));
        Assert.Throws<NotSupportedException>(() => JsonSerializer.Deserialize<SecretToken>("\"x\""));
    }

    [Fact]
    public void Constructor_NullEmptyOrBlank_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new SecretToken(null!));
        Assert.Throws<ArgumentException>(() => new SecretToken(string.Empty));
        Assert.Throws<ArgumentException>(() => new SecretToken("   "));
    }

    [Fact]
    public void LastFour_ShortToken_IsNotShown()
    {
        Assert.Null(new SecretToken("short-value").LastFour);
        Assert.Equal("CDEF", new SecretToken(FakeToken).LastFour);
    }

    [Fact]
    public void ProtectedToken_ToString_NeverShowsTheBytes()
    {
        var protectedToken = new ProtectedToken([1, 2, 3, 4]);

        Assert.Equal("[ciphertext]", protectedToken.ToString());
        Assert.Equal(4, protectedToken.Length);
        byte[] copy = protectedToken.ToArray();
        copy[0] = 99;
        Assert.Equal(1, protectedToken.ToArray()[0]);
    }

    [Fact]
    public void Value_AnyNonBlankString_NeverAppearsInTextFormattingOrJsonFailure()
    {
        int samples = 0;
        Gen.String[Gen.Char.AlphaNumeric, 16, 40].Sample(
            value =>
            {
                Interlocked.Increment(ref samples);
                var token = new SecretToken(value);
                string formatted = $"{token}|{token.ToString()}|{string.Format(CultureInfo.InvariantCulture, "{0}", token)}";
                NotSupportedException failure = Assert.Throws<NotSupportedException>(() => JsonSerializer.Serialize(token));

                Assert.DoesNotContain(value, formatted, StringComparison.Ordinal);
                Assert.DoesNotContain(value, failure.Message, StringComparison.Ordinal);
                Assert.Equal(value, token.Reveal());
            },
            iter: Iterations);
        Assert.True(samples >= Iterations);
    }
}
