using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="SocialPublishingOptions"/>.</summary>
public sealed class SocialPublishingOptionsTests
{
    private const string Thumbprint = "AABBCCDDEEFF00112233445566778899AABBCCDD";

    [Fact]
    public void New_Default_HasDesignDefaultsAndIsValid()
    {
        var options = new SocialPublishingOptions();

        Assert.False(options.PublishingEnabled);
        Assert.False(options.LiveModeApproved);
        Assert.False(options.DiagnosticEnabled);
        Assert.Equal("v27.0", options.GraphApiVersion);
        Assert.Equal("FacebookLogin", options.RoutePolicy);
        Assert.Equal(7, options.TokenWarningDays);
        Assert.Equal(15, options.MinimumLeadMinutes);
        Assert.Equal(15, options.ContainerLeadMinutes);
        Assert.Equal(30, options.LateStartToleranceMinutes);
        Assert.Equal("America/Los_Angeles", options.SchedulingZone);
        Assert.Equal(120, options.DeliveryWindowMinutes);
        Assert.Equal(3, options.MaxAttempts);
        Assert.Equal(10, options.LeaseMinutes);
        Assert.Equal(30, options.SchedulerPollSeconds);
        Assert.Equal(30, options.PreparedImageRetentionDays);
        Assert.Equal(24, options.PreparedImagePurgeIntervalHours);
        Assert.Equal(7, options.UnresolvedFailureAttentionDays);
        Assert.Equal("LocalMachine", options.DataProtection.CertificateStoreLocation);
        Assert.Equal("My", options.DataProtection.CertificateStoreName);
        Assert.Equal("PenguinPlank.SocialPublishing", options.DataProtection.ApplicationName);
        Assert.Equal([60, 30, 7], options.DataProtection.CertificateExpiryWarningDays);
        Assert.Empty(options.DataProtection.PreviousCertificateThumbprints);
        Assert.Equal(TimeSpan.FromMinutes(30), options.LateStartTolerance);
        Assert.Equal(TimeSpan.FromMinutes(15), options.ContainerLead);
        Assert.True(options.Validate().IsSuccess);
    }

    [Theory]
    [InlineData(nameof(SocialPublishingOptions.TokenWarningDays), 1, 30)]
    [InlineData(nameof(SocialPublishingOptions.MinimumLeadMinutes), 10, 1440)]
    [InlineData(nameof(SocialPublishingOptions.ContainerLeadMinutes), 5, 360)]
    [InlineData(nameof(SocialPublishingOptions.LateStartToleranceMinutes), 0, 360)]
    [InlineData(nameof(SocialPublishingOptions.DeliveryWindowMinutes), 10, 1440)]
    [InlineData(nameof(SocialPublishingOptions.MaxAttempts), 1, 10)]
    [InlineData(nameof(SocialPublishingOptions.LeaseMinutes), 2, 60)]
    [InlineData(nameof(SocialPublishingOptions.SchedulerPollSeconds), 5, 300)]
    [InlineData(nameof(SocialPublishingOptions.PreparedImageRetentionDays), 1, 3650)]
    [InlineData(nameof(SocialPublishingOptions.PreparedImagePurgeIntervalHours), 1, 168)]
    [InlineData(nameof(SocialPublishingOptions.UnresolvedFailureAttentionDays), 1, 90)]
    public void Validate_NumericOptionAtBounds_SucceedsAndOutsideFailsNamingOption(string option, int minimum, int maximum)
    {
        Assert.True(WithOption(option, minimum).Validate().IsSuccess);
        Assert.True(WithOption(option, maximum).Validate().IsSuccess);

        foreach (int outside in new[] { minimum - 1, maximum + 1 })
        {
            Result result = WithOption(option, outside).Validate();

            Assert.True(result.IsFailure);
            Assert.Equal(ErrorCode.Validation, result.Error.Code);
            Assert.Contains($"SocialPublishing:{option}", result.Error.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("Pacific Standard Time")]
    [InlineData("Not/AZone")]
    public void Validate_InvalidSchedulingZone_NamesOption(string zone)
    {
        var options = new SocialPublishingOptions { SchedulingZone = zone };

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("SchedulingZone", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_UnknownRoutePolicy_NamesOption()
    {
        var options = new SocialPublishingOptions { RoutePolicy = "Other" };

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("RoutePolicy", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_BackoffMaxDelayBelowInitial_NamesOption()
    {
        var options = new SocialPublishingOptions
        {
            Backoff = new RetryBackoffOptions(3, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1), 0.2, TimeSpan.Zero),
        };

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("Backoff:MaxDelay", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_PublishingEnabledWithoutThumbprint_NamesThumbprint()
    {
        var options = EnabledOptions();
        options.DataProtection.CertificateThumbprint = string.Empty;

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("DataProtection:CertificateThumbprint", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_PublishingEnabledWithoutKeyRingPath_NamesKeyRingPath()
    {
        var options = EnabledOptions();
        options.DataProtection.KeyRingPath = " ";

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("DataProtection:KeyRingPath", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_PublishingEnabledWithThumbprintAndKeyRing_Succeeds()
    {
        Assert.True(EnabledOptions().Validate().IsSuccess);
    }

    [Fact]
    public void Validate_ThumbprintEqualsTlsThumbprintIgnoringCaseAndSpaces_Fails()
    {
        var options = EnabledOptions();

        Result result = options.Validate("aa bb cc dd ee ff 00 11 22 33 44 55 66 77 88 99 aa bb cc dd");

        Assert.True(result.IsFailure);
        Assert.Contains("HTTPS certificate", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_ThumbprintDiffersFromTlsThumbprint_Succeeds()
    {
        Assert.True(EnabledOptions().Validate("1111111111111111111111111111111111111111").IsSuccess);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(366)]
    public void Validate_WarningDayOutOfRange_NamesOption(int days)
    {
        var options = new SocialPublishingOptions();
        options.DataProtection.CertificateExpiryWarningDays = [60, days];

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("CertificateExpiryWarningDays", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_WarningDaysBoundsAreAllowed()
    {
        var options = new SocialPublishingOptions();
        options.DataProtection.CertificateExpiryWarningDays = [365, 1];

        Assert.True(options.Validate().IsSuccess);
    }

    [Fact]
    public void Validate_DuplicateWarningDays_NamesOption()
    {
        var options = new SocialPublishingOptions();
        options.DataProtection.CertificateExpiryWarningDays = [30, 7, 30];

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("CertificateExpiryWarningDays", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_UnknownStoreLocation_NamesOption()
    {
        var options = new SocialPublishingOptions();
        options.DataProtection.CertificateStoreLocation = "Elsewhere";

        Result result = options.Validate();

        Assert.True(result.IsFailure);
        Assert.Contains("CertificateStoreLocation", result.Error.Message, StringComparison.Ordinal);
    }

    private static SocialPublishingOptions EnabledOptions()
    {
        var options = new SocialPublishingOptions { PublishingEnabled = true, FacebookPageId = "1234567890" };
        options.DataProtection.CertificateThumbprint = Thumbprint;
        options.DataProtection.KeyRingPath = @"D:\PenguinPlank\keys\social-publishing";
        return options;
    }

    private static SocialPublishingOptions WithOption(string option, int value)
    {
        var options = new SocialPublishingOptions();
        switch (option)
        {
            case nameof(SocialPublishingOptions.TokenWarningDays): options.TokenWarningDays = value; break;
            case nameof(SocialPublishingOptions.MinimumLeadMinutes): options.MinimumLeadMinutes = value; break;
            case nameof(SocialPublishingOptions.ContainerLeadMinutes): options.ContainerLeadMinutes = value; break;
            case nameof(SocialPublishingOptions.LateStartToleranceMinutes): options.LateStartToleranceMinutes = value; break;
            case nameof(SocialPublishingOptions.DeliveryWindowMinutes): options.DeliveryWindowMinutes = value; break;
            case nameof(SocialPublishingOptions.MaxAttempts):
                options.MaxAttempts = value;
                options.Backoff = options.Backoff with { MaxAttempts = value };
                break;
            case nameof(SocialPublishingOptions.LeaseMinutes): options.LeaseMinutes = value; break;
            case nameof(SocialPublishingOptions.SchedulerPollSeconds): options.SchedulerPollSeconds = value; break;
            case nameof(SocialPublishingOptions.PreparedImageRetentionDays): options.PreparedImageRetentionDays = value; break;
            case nameof(SocialPublishingOptions.PreparedImagePurgeIntervalHours): options.PreparedImagePurgeIntervalHours = value; break;
            case nameof(SocialPublishingOptions.UnresolvedFailureAttentionDays): options.UnresolvedFailureAttentionDays = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(option));
        }

        return options;
    }
}
