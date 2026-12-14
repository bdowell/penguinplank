using System.Globalization;
using System.Text.RegularExpressions;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// Validated settings for social publishing. The composition root binds the
/// <c>SocialPublishing</c> configuration section to this plain object and fails startup when
/// <see cref="Validate"/> fails. Publishing is disabled by default. The Meta app ID and app secret are
/// not options; they come from a protected secret source.
/// </summary>
public sealed partial class SocialPublishingOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "SocialPublishing";

    /// <summary>The route policy that uses Facebook Login.</summary>
    public const string FacebookLoginRoutePolicy = "FacebookLogin";

    /// <summary>The candidate route policy that uses Instagram Login.</summary>
    public const string InstagramLoginRoutePolicy = "InstagramLogin";

    /// <summary>The default Graph API version.</summary>
    public const string DefaultGraphApiVersion = "v27.0";

    /// <summary>The default scheduling zone (an IANA id).</summary>
    public const string DefaultSchedulingZone = "America/Los_Angeles";

    /// <summary>The default Data Protection application name.</summary>
    public const string DefaultDataProtectionApplicationName = "PenguinPlank.SocialPublishing";

    /// <summary>The default token warning lead, in days.</summary>
    public const int DefaultTokenWarningDays = 7;

    /// <summary>The smallest token warning lead, in days.</summary>
    public const int MinimumTokenWarningDays = 1;

    /// <summary>The largest token warning lead, in days.</summary>
    public const int MaximumTokenWarningDays = 30;

    /// <summary>The default minimum lead between approval and planned time, in minutes.</summary>
    public const int DefaultMinimumLeadMinutes = 15;

    /// <summary>The smallest minimum lead, in minutes.</summary>
    public const int MinimumMinimumLeadMinutes = 10;

    /// <summary>The largest minimum lead, in minutes.</summary>
    public const int MaximumMinimumLeadMinutes = 1440;

    /// <summary>The default Instagram container lead, in minutes.</summary>
    public const int DefaultContainerLeadMinutes = 15;

    /// <summary>The smallest container lead, in minutes.</summary>
    public const int MinimumContainerLeadMinutes = 5;

    /// <summary>The largest container lead, in minutes.</summary>
    public const int MaximumContainerLeadMinutes = 360;

    /// <summary>The default late start tolerance, in minutes.</summary>
    public const int DefaultLateStartToleranceMinutes = 30;

    /// <summary>The smallest late start tolerance, in minutes.</summary>
    public const int MinimumLateStartToleranceMinutes = 0;

    /// <summary>The largest late start tolerance, in minutes.</summary>
    public const int MaximumLateStartToleranceMinutes = 360;

    /// <summary>The default delivery link window, in minutes.</summary>
    public const int DefaultDeliveryWindowMinutes = 120;

    /// <summary>The smallest delivery link window, in minutes.</summary>
    public const int MinimumDeliveryWindowMinutes = 10;

    /// <summary>The largest delivery link window, in minutes.</summary>
    public const int MaximumDeliveryWindowMinutes = 1440;

    /// <summary>The default maximum number of attempts.</summary>
    public const int DefaultMaxAttempts = 3;

    /// <summary>The smallest maximum number of attempts.</summary>
    public const int MinimumMaxAttempts = 1;

    /// <summary>The largest maximum number of attempts.</summary>
    public const int MaximumMaxAttempts = 10;

    /// <summary>The default claim lease, in minutes.</summary>
    public const int DefaultLeaseMinutes = 10;

    /// <summary>The smallest claim lease, in minutes.</summary>
    public const int MinimumLeaseMinutes = 2;

    /// <summary>The largest claim lease, in minutes.</summary>
    public const int MaximumLeaseMinutes = 60;

    /// <summary>The default scheduler poll interval, in seconds.</summary>
    public const int DefaultSchedulerPollSeconds = 30;

    /// <summary>The smallest scheduler poll interval, in seconds.</summary>
    public const int MinimumSchedulerPollSeconds = 5;

    /// <summary>The largest scheduler poll interval, in seconds.</summary>
    public const int MaximumSchedulerPollSeconds = 300;

    /// <summary>The default prepared image retention, in days.</summary>
    public const int DefaultPreparedImageRetentionDays = 30;

    /// <summary>The smallest prepared image retention, in days.</summary>
    public const int MinimumPreparedImageRetentionDays = 1;

    /// <summary>The largest prepared image retention, in days.</summary>
    public const int MaximumPreparedImageRetentionDays = 3650;

    /// <summary>The default prepared image purge interval, in hours.</summary>
    public const int DefaultPreparedImagePurgeIntervalHours = 24;

    /// <summary>The smallest prepared image purge interval, in hours.</summary>
    public const int MinimumPreparedImagePurgeIntervalHours = 1;

    /// <summary>The largest prepared image purge interval, in hours.</summary>
    public const int MaximumPreparedImagePurgeIntervalHours = 168;

    /// <summary>The default age, in days, after which an unresolved failure needs Owner attention.</summary>
    public const int DefaultUnresolvedFailureAttentionDays = 7;

    /// <summary>The smallest unresolved failure attention age, in days.</summary>
    public const int MinimumUnresolvedFailureAttentionDays = 1;

    /// <summary>The largest unresolved failure attention age, in days.</summary>
    public const int MaximumUnresolvedFailureAttentionDays = 90;

    /// <summary>When false (the default), nothing is published.</summary>
    public bool PublishingEnabled { get; set; }

    /// <summary>Records that the Owner approved live mode. False by default; no code changes the Meta app mode.</summary>
    public bool LiveModeApproved { get; set; }

    /// <summary>When true, a diagnostic run is allowed even while publishing is disabled. False by default.</summary>
    public bool DiagnosticEnabled { get; set; }

    /// <summary>The Facebook Page identifier. Empty until configured; required when <see cref="PublishingEnabled"/> is true.</summary>
    public string FacebookPageId { get; set; } = string.Empty;

    /// <summary>The Graph API version in the form <c>v&lt;major&gt;.&lt;minor&gt;</c>, such as <c>v27.0</c>. It is used in a URL path.</summary>
    public string GraphApiVersion { get; set; } = DefaultGraphApiVersion;

    /// <summary>The Meta route policy: <see cref="FacebookLoginRoutePolicy"/> or <see cref="InstagramLoginRoutePolicy"/>.</summary>
    public string RoutePolicy { get; set; } = FacebookLoginRoutePolicy;

    /// <summary>Days before token expiry at which a warning appears. Allowed range 1 to 30.</summary>
    public int TokenWarningDays { get; set; } = DefaultTokenWarningDays;

    /// <summary>The least time between approval and the planned time, in minutes. Allowed range 10 to 1440.</summary>
    public int MinimumLeadMinutes { get; set; } = DefaultMinimumLeadMinutes;

    /// <summary>How long before the planned time an Instagram container may be created, in minutes. Allowed range 5 to 360.</summary>
    public int ContainerLeadMinutes { get; set; } = DefaultContainerLeadMinutes;

    /// <summary>
    /// The one value for late start and missed-post recovery, in minutes. Allowed range 0 to 360.
    /// There is no separate missed-post option.
    /// </summary>
    public int LateStartToleranceMinutes { get; set; } = DefaultLateStartToleranceMinutes;

    /// <summary>The IANA zone id used to show and enter scheduled times.</summary>
    public string SchedulingZone { get; set; } = DefaultSchedulingZone;

    /// <summary>How long a delivery link stays valid, in minutes. Allowed range 10 to 1440.</summary>
    public int DeliveryWindowMinutes { get; set; } = DefaultDeliveryWindowMinutes;

    /// <summary>The maximum number of publish attempts. Allowed range 1 to 10.</summary>
    public int MaxAttempts { get; set; } = DefaultMaxAttempts;

    /// <summary>
    /// The retry backoff limits for a transient Meta failure. <see cref="RetryBackoffOptions.MaxAttempts"/> must equal
    /// <see cref="MaxAttempts"/>, which is the one authoritative attempt count; validation rejects any difference.
    /// </summary>
    public RetryBackoffOptions Backoff { get; set; } = new(
        MaxAttempts: DefaultMaxAttempts,
        InitialDelay: TimeSpan.FromMinutes(1),
        MaxDelay: TimeSpan.FromMinutes(15),
        JitterRatio: 0.2,
        MinimumInterval: TimeSpan.FromSeconds(30));

    /// <summary>The claim lease, in minutes. Allowed range 2 to 60.</summary>
    public int LeaseMinutes { get; set; } = DefaultLeaseMinutes;

    /// <summary>The scheduler poll interval, in seconds. Allowed range 5 to 300.</summary>
    public int SchedulerPollSeconds { get; set; } = DefaultSchedulerPollSeconds;

    /// <summary>Days a prepared image is kept after terminal publication or cancellation. Allowed range 1 to 3650.</summary>
    public int PreparedImageRetentionDays { get; set; } = DefaultPreparedImageRetentionDays;

    /// <summary>Hours between purge runs. Allowed range 1 to 168.</summary>
    public int PreparedImagePurgeIntervalHours { get; set; } = DefaultPreparedImagePurgeIntervalHours;

    /// <summary>Age in days after which an uncancelled, unresolved failed job needs Owner attention. Allowed range 1 to 90.</summary>
    public int UnresolvedFailureAttentionDays { get; set; } = DefaultUnresolvedFailureAttentionDays;

    /// <summary>The Instagram image limits. Defaults to <see cref="InstagramImageLimits.G1Defaults"/>.</summary>
    public InstagramImageLimits InstagramImageLimits { get; set; } = InstagramImageLimits.G1Defaults;

    /// <summary>
    /// The Facebook image limits. Defaults to <see cref="FacebookImageLimits.Unverified"/>, where every limit is unset and
    /// reported as unverified rather than assumed.
    /// </summary>
    public FacebookImageLimits FacebookImageLimits { get; set; } = FacebookImageLimits.Unverified;

    /// <summary>The limits applied before decoding a source image. Defaults to <see cref="PenguinPlank.Domain.Marketing.Publishing.ImageDecodeLimits.Default"/>.</summary>
    public ImageDecodeLimits ImageDecodeLimits { get; set; } = ImageDecodeLimits.Default;

    /// <summary>The Data Protection and token vault certificate settings.</summary>
    public SocialPublishingDataProtectionOptions DataProtection { get; set; } = new();

    /// <summary>The late start tolerance as a duration. Only meaningful when <see cref="Validate"/> succeeds.</summary>
    public TimeSpan LateStartTolerance => TimeSpan.FromMinutes(LateStartToleranceMinutes);

    /// <summary>The container lead as a duration. Only meaningful when <see cref="Validate"/> succeeds.</summary>
    public TimeSpan ContainerLead => TimeSpan.FromMinutes(ContainerLeadMinutes);

    /// <summary>Checks that every setting is in range and that the certificate settings are usable.</summary>
    /// <param name="tlsCertificateThumbprint">
    /// The configured HTTPS certificate thumbprint, if any. The Data Protection certificate must differ from it.
    /// </param>
    /// <returns>Success, or a validation failure naming the first failing option.</returns>
    public Result Validate(string? tlsCertificateThumbprint = null)
    {
        Result result = ValidateTopLevel();
        if (result.IsFailure)
        {
            return result;
        }

        result = ValidateBackoff();
        if (result.IsFailure)
        {
            return result;
        }

        result = ValidateImageLimits();
        if (result.IsFailure)
        {
            return result;
        }

        if (DataProtection is null)
        {
            return Fail("DataProtection", "must be present.");
        }

        return DataProtection.Validate(PublishingEnabled, tlsCertificateThumbprint);
    }

    internal static Result Fail(string option, string requirement) =>
        Result.Failure(ErrorCode.Validation, $"{SectionName}:{option} {requirement}");

    internal static Result CheckRange(string option, int value, int minimum, int maximum) =>
        value < minimum || value > maximum
            ? Fail(
                option,
                string.Create(CultureInfo.InvariantCulture, $"must be between {minimum} and {maximum}."))
            : Result.Success();

    private Result ValidateTopLevel()
    {
        if (string.IsNullOrWhiteSpace(GraphApiVersion))
        {
            return Fail(nameof(GraphApiVersion), "is required.");
        }

        if (!GraphApiVersionPattern().IsMatch(GraphApiVersion))
        {
            return Fail(nameof(GraphApiVersion), "must have the form v<major>.<minor>, such as v27.0.");
        }

        if (PublishingEnabled && string.IsNullOrWhiteSpace(FacebookPageId))
        {
            return Fail(nameof(FacebookPageId), "is required when PublishingEnabled is true.");
        }

        if (RoutePolicy is not (FacebookLoginRoutePolicy or InstagramLoginRoutePolicy))
        {
            return Fail(
                nameof(RoutePolicy),
                $"must be {FacebookLoginRoutePolicy} or {InstagramLoginRoutePolicy}.");
        }

        if (!IsIanaZoneId(SchedulingZone))
        {
            return Fail(nameof(SchedulingZone), "must be a valid IANA time zone id such as America/Los_Angeles.");
        }

        (string Name, int Value, int Minimum, int Maximum)[] ranges =
        [
            (nameof(TokenWarningDays), TokenWarningDays, MinimumTokenWarningDays, MaximumTokenWarningDays),
            (nameof(MinimumLeadMinutes), MinimumLeadMinutes, MinimumMinimumLeadMinutes, MaximumMinimumLeadMinutes),
            (nameof(ContainerLeadMinutes), ContainerLeadMinutes, MinimumContainerLeadMinutes, MaximumContainerLeadMinutes),
            (
                nameof(LateStartToleranceMinutes),
                LateStartToleranceMinutes,
                MinimumLateStartToleranceMinutes,
                MaximumLateStartToleranceMinutes),
            (nameof(DeliveryWindowMinutes), DeliveryWindowMinutes, MinimumDeliveryWindowMinutes, MaximumDeliveryWindowMinutes),
            (nameof(MaxAttempts), MaxAttempts, MinimumMaxAttempts, MaximumMaxAttempts),
            (nameof(LeaseMinutes), LeaseMinutes, MinimumLeaseMinutes, MaximumLeaseMinutes),
            (nameof(SchedulerPollSeconds), SchedulerPollSeconds, MinimumSchedulerPollSeconds, MaximumSchedulerPollSeconds),
            (
                nameof(PreparedImageRetentionDays),
                PreparedImageRetentionDays,
                MinimumPreparedImageRetentionDays,
                MaximumPreparedImageRetentionDays),
            (
                nameof(PreparedImagePurgeIntervalHours),
                PreparedImagePurgeIntervalHours,
                MinimumPreparedImagePurgeIntervalHours,
                MaximumPreparedImagePurgeIntervalHours),
            (
                nameof(UnresolvedFailureAttentionDays),
                UnresolvedFailureAttentionDays,
                MinimumUnresolvedFailureAttentionDays,
                MaximumUnresolvedFailureAttentionDays),
        ];

        foreach ((string name, int value, int minimum, int maximum) in ranges)
        {
            Result check = CheckRange(name, value, minimum, maximum);
            if (check.IsFailure)
            {
                return check;
            }
        }

        return Result.Success();
    }

    private Result ValidateBackoff()
    {
        RetryBackoffOptions? backoff = Backoff;
        if (backoff is null)
        {
            return Fail(nameof(Backoff), "must be present.");
        }

        if (backoff.MaxAttempts != MaxAttempts)
        {
            return Fail(
                $"{nameof(Backoff)}:{nameof(RetryBackoffOptions.MaxAttempts)}",
                string.Create(CultureInfo.InvariantCulture, $"must equal {nameof(MaxAttempts)} ({MaxAttempts}), the one authoritative attempt count."));
        }

        if (backoff.InitialDelay <= TimeSpan.Zero)
        {
            return Fail($"{nameof(Backoff)}:{nameof(RetryBackoffOptions.InitialDelay)}", "must be positive.");
        }

        if (backoff.MaxDelay < backoff.InitialDelay)
        {
            return Fail($"{nameof(Backoff)}:{nameof(RetryBackoffOptions.MaxDelay)}", "must be at least the initial delay.");
        }

        if (double.IsNaN(backoff.JitterRatio) || backoff.JitterRatio < 0 || backoff.JitterRatio > 1)
        {
            return Fail($"{nameof(Backoff)}:{nameof(RetryBackoffOptions.JitterRatio)}", "must be between 0 and 1.");
        }

        return backoff.MinimumInterval < TimeSpan.Zero
            ? Fail($"{nameof(Backoff)}:{nameof(RetryBackoffOptions.MinimumInterval)}", "must not be negative.")
            : Result.Success();
    }

    // ASCII digits only; \z (not $) so a trailing newline does not slip into the URL path.
    [GeneratedRegex(@"^v[0-9]{1,4}\.[0-9]{1,4}\z", RegexOptions.CultureInvariant)]
    private static partial Regex GraphApiVersionPattern();

    private Result ValidateImageLimits()
    {
        Result result = ImageLimitOptionsValidator.ValidateInstagram(InstagramImageLimits);
        if (result.IsFailure)
        {
            return result;
        }

        result = ImageLimitOptionsValidator.ValidateFacebook(FacebookImageLimits);
        return result.IsFailure ? result : ImageLimitOptionsValidator.ValidateDecode(ImageDecodeLimits);
    }

    private static bool IsIanaZoneId(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return false;
        }

        // IANA ids are Area/Location (or UTC); Windows display ids such as "Pacific Standard Time" are rejected
        // so Windows and Linux resolve the same configured value the same way.
        bool looksIana = zoneId == "UTC" || zoneId.Contains('/', StringComparison.Ordinal);
        return looksIana && TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out _);
    }
}
