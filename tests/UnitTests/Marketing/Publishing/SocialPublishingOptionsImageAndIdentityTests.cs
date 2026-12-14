using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Tests for the image limit, attempt, Graph version, thumbprint and Page id rules of <see cref="SocialPublishingOptions"/>.</summary>
public sealed class SocialPublishingOptionsImageAndIdentityTests
{
    private const string Thumbprint = "AABBCCDDEEFF00112233445566778899AABBCCDD";
    private const string OtherThumbprint = "1111111111111111111111111111111111111111";

    [Fact]
    public void New_Default_UsesG1InstagramLimitsUnverifiedFacebookAndDefaultDecodeLimits()
    {
        var options = new SocialPublishingOptions();

        Assert.Equal(InstagramImageLimits.G1Defaults, options.InstagramImageLimits);
        Assert.Same(FacebookImageLimits.Unverified, options.FacebookImageLimits);
        Assert.Same(ImageDecodeLimits.Default, options.ImageDecodeLimits);
    }

    [Fact]
    public void Validate_CustomValidInstagramLimits_Succeeds()
    {
        var options = new SocialPublishingOptions
        {
            InstagramImageLimits = InstagramImageLimits.G1Defaults with { MaximumBytes = 4_000_000, MinimumWidth = 400 },
        };

        Assert.True(options.Validate().IsSuccess);
    }

    [Theory]
    [InlineData("MaximumBytes", 0L, 320, 1440)]
    [InlineData("MaximumBytes", -1L, 320, 1440)]
    [InlineData("MinimumWidth", 8_000_000L, 0, 1440)]
    [InlineData("MaximumWidth", 8_000_000L, 320, 319)]
    public void Validate_InvalidInstagramLimit_NamesTheLimit(string name, long bytes, int minimumWidth, int maximumWidth)
    {
        var options = new SocialPublishingOptions
        {
            InstagramImageLimits = new InstagramImageLimits(
                bytes,
                minimumWidth,
                maximumWidth,
                AspectRatio.FourToFive,
                AspectRatio.OnePointNineOneToOne),
        };

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains($"InstagramImageLimits:{name}", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_InstagramMinimumRatioAboveMaximum_NamesMaximumRatio()
    {
        var options = new SocialPublishingOptions
        {
            InstagramImageLimits = InstagramImageLimits.G1Defaults with
            {
                MinimumAspectRatio = AspectRatio.OnePointNineOneToOne,
                MaximumAspectRatio = AspectRatio.FourToFive,
            },
        };

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("InstagramImageLimits:MaximumAspectRatio", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_InstagramRatioNotConstructed_NamesMinimumRatio()
    {
        var options = new SocialPublishingOptions
        {
            InstagramImageLimits = InstagramImageLimits.G1Defaults with { MinimumAspectRatio = default },
        };

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("InstagramImageLimits:MinimumAspectRatio", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_NullImageLimits_NamesEachOption()
    {
        Assert.Contains("InstagramImageLimits", new SocialPublishingOptions { InstagramImageLimits = null! }.Validate().Error.Message, StringComparison.Ordinal);
        Assert.Contains("FacebookImageLimits", new SocialPublishingOptions { FacebookImageLimits = null! }.Validate().Error.Message, StringComparison.Ordinal);
        Assert.Contains("ImageDecodeLimits", new SocialPublishingOptions { ImageDecodeLimits = null! }.Validate().Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_FullyConfiguredFacebookLimits_Succeeds()
    {
        var options = new SocialPublishingOptions
        {
            FacebookImageLimits = new FacebookImageLimits(
                [ImageFileFormat.Jpeg],
                MaximumBytes: 10_000_000,
                MinimumWidth: 200,
                MaximumWidth: 2048,
                MinimumAspectRatio: AspectRatio.FourToFive,
                MaximumAspectRatio: AspectRatio.OnePointNineOneToOne),
        };

        Assert.True(options.Validate().IsSuccess);
    }

    [Theory]
    [InlineData("MaximumBytes")]
    [InlineData("MinimumWidth")]
    [InlineData("MaximumWidth")]
    [InlineData("MinimumAspectRatio")]
    [InlineData("MaximumAspectRatio")]
    [InlineData("AcceptedFormats")]
    public void Validate_InvalidFacebookLimit_NamesTheLimit(string name)
    {
        FacebookImageLimits limits = name switch
        {
            "MaximumBytes" => new FacebookImageLimits(MaximumBytes: 0),
            "MinimumWidth" => new FacebookImageLimits(MinimumWidth: -1),
            "MaximumWidth" => new FacebookImageLimits(MinimumWidth: 500, MaximumWidth: 400),
            "MinimumAspectRatio" => new FacebookImageLimits(MinimumAspectRatio: default(AspectRatio)),
            "MaximumAspectRatio" => new FacebookImageLimits(
                MinimumAspectRatio: AspectRatio.OnePointNineOneToOne,
                MaximumAspectRatio: AspectRatio.FourToFive),
            _ => new FacebookImageLimits(AcceptedFormats: []),
        };
        var options = new SocialPublishingOptions { FacebookImageLimits = limits };

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains($"FacebookImageLimits:{name}", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_BackoffMaxAttemptsDiffersFromMaxAttempts_NamesBackoffMaxAttempts()
    {
        var options = new SocialPublishingOptions
        {
            MaxAttempts = 5,
            Backoff = new RetryBackoffOptions(3, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(15), 0.2, TimeSpan.Zero),
        };

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("Backoff:MaxAttempts", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_BackoffMaxAttemptsEqualsMaxAttempts_Succeeds()
    {
        var options = new SocialPublishingOptions
        {
            MaxAttempts = 5,
            Backoff = new RetryBackoffOptions(5, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(15), 0.2, TimeSpan.Zero),
        };

        Assert.True(options.Validate().IsSuccess);
    }

    [Theory]
    [InlineData("v27.0")]
    [InlineData("v1.0")]
    [InlineData("v100.12")]
    public void Validate_GraphApiVersionWellFormed_Succeeds(string version)
    {
        Assert.True(new SocialPublishingOptions { GraphApiVersion = version }.Validate().IsSuccess);
    }

    [Theory]
    [InlineData("27.0")]
    [InlineData("v27")]
    [InlineData("v27.")]
    [InlineData("V27.0")]
    [InlineData("v27.0.1")]
    [InlineData("v27.0\n")]
    [InlineData("v27.0/../me")]
    [InlineData("v27.0?x=1")]
    [InlineData("v٢٧.٠")]
    [InlineData(" v27.0")]
    [InlineData("v-1.0")]
    public void Validate_GraphApiVersionMalformed_NamesOption(string version)
    {
        Result result = new SocialPublishingOptions { GraphApiVersion = version }.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("GraphApiVersion", result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_PublishingEnabledWithoutFacebookPageId_NamesOption(string pageId)
    {
        SocialPublishingOptions options = Enabled();
        options.FacebookPageId = pageId;

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("FacebookPageId", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_PublishingDisabledWithoutFacebookPageId_Succeeds()
    {
        Assert.True(new SocialPublishingOptions { FacebookPageId = string.Empty }.Validate().IsSuccess);
    }

    [Theory]
    [InlineData("\u200EAA BB CC DD EE FF 00 11 22 33 44 55 66 77 88 99 AA BB CC DD")]
    [InlineData("\uFEFFaabbccddeeff00112233445566778899aabbccdd")]
    [InlineData("\u202AAABBCCDDEEFF00112233445566778899AABBCCDD\u202C")]
    [InlineData("\u200FAA\u202DBB\u202E CC\u202BDDEEFF00112233445566778899AABBCCDD")]
    [InlineData("AABB\tCCDD\r\nEEFF00112233445566778899AABBCCDD")]
    public void Validate_TlsThumbprintWithInvisibleCharactersOrSpaces_StillEqualsActiveThumbprint(string tlsThumbprint)
    {
        Result result = Enabled().Validate(tlsThumbprint);

        Assert.True(result.IsFailure);
        Assert.Contains("DataProtection:CertificateThumbprint", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_ActiveThumbprintCopiedWithLeftToRightMark_StillEqualsTlsThumbprint()
    {
        SocialPublishingOptions options = Enabled();
        options.DataProtection.CertificateThumbprint = "\u200E" + Thumbprint;

        Assert.True(options.Validate(Thumbprint).IsFailure);
    }

    [Fact]
    public void Validate_ActiveThumbprintOnlyInvisibleCharacters_IsTreatedAsMissing()
    {
        SocialPublishingOptions options = Enabled();
        options.DataProtection.CertificateThumbprint = "\u200E \uFEFF";

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("DataProtection:CertificateThumbprint", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_PreviousThumbprintEqualsActiveIgnoringInvisibleCharacters_NamesPreviousThumbprints()
    {
        SocialPublishingOptions options = Enabled();
        options.DataProtection.PreviousCertificateThumbprints = [OtherThumbprint, "\u200E" + Thumbprint.ToLowerInvariant()];

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("DataProtection:PreviousCertificateThumbprints", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_PreviousThumbprintEqualsTls_NamesPreviousThumbprints()
    {
        SocialPublishingOptions options = Enabled();
        options.DataProtection.PreviousCertificateThumbprints = [OtherThumbprint];

        Result result = options.Validate(" 11 11 11 11 11 11 11 11 11 11 11 11 11 11 11 11 11 11 11 11 ");

        Assert.True(result.IsFailure);
        Assert.Contains("DataProtection:PreviousCertificateThumbprints", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("HTTPS", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_PreviousThumbprintOnlyInvisibleCharacters_IsEmptyAndRejected()
    {
        SocialPublishingOptions options = Enabled();
        options.DataProtection.PreviousCertificateThumbprints = ["\u200E"];

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("DataProtection:PreviousCertificateThumbprints", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_DistinctPreviousThumbprints_Succeeds()
    {
        SocialPublishingOptions options = Enabled();
        options.DataProtection.PreviousCertificateThumbprints = [OtherThumbprint, "2222222222222222222222222222222222222222"];

        Assert.True(options.Validate("3333333333333333333333333333333333333333").IsSuccess);
    }

    private static SocialPublishingOptions Enabled()
    {
        var options = new SocialPublishingOptions { PublishingEnabled = true, FacebookPageId = "1234567890" };
        options.DataProtection.CertificateThumbprint = Thumbprint;
        options.DataProtection.KeyRingPath = @"D:\PenguinPlank\keys\social-publishing";
        return options;
    }
}
