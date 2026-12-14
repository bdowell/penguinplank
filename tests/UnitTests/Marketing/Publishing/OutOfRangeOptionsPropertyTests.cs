using CsCheck;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 2: Out-of-range options fail validation by name**
/// <para>
/// For any <see cref="SocialPublishingOptions"/> with at least one value outside its documented range (including
/// LateStartToleranceMinutes, PreparedImageRetentionDays, UnresolvedFailureAttentionDays, LeaseMinutes, a
/// CertificateExpiryWarningDays list with an out-of-range or duplicate value, an invalid SchedulingZone, or a Data
/// Protection thumbprint equal to the TLS thumbprint when publishing is enabled, ignoring case, spaces and invisible format
/// characters; a previous thumbprint equal to the current or TLS one; a malformed GraphApiVersion; a missing FacebookPageId
/// while publishing is enabled; or a Backoff.MaxAttempts that differs from MaxAttempts), Validate returns a failure whose
/// message names that option, and for any options with all values in range Validate succeeds.
/// </para>
/// Validates: Requirements 1.7, 4.16, 4.18, 14.5, 25.1, 28.2, 28.10
/// </summary>
public sealed class OutOfRangeOptionsPropertyTests
{
    private const int Iterations = 200;
    private const string KeyRingPath = @"D:\PenguinPlank\keys\social-publishing";

    private sealed record NumericOption(string Name, int Minimum, int Maximum, Action<SocialPublishingOptions, int> Set);

    private sealed record Violation(string ExpectedName, Action<SocialPublishingOptions> Apply, string? TlsThumbprint);

    private static readonly NumericOption[] s_numericOptions =
    [
        new(nameof(SocialPublishingOptions.TokenWarningDays), SocialPublishingOptions.MinimumTokenWarningDays, SocialPublishingOptions.MaximumTokenWarningDays, (o, v) => o.TokenWarningDays = v),
        new(nameof(SocialPublishingOptions.MinimumLeadMinutes), SocialPublishingOptions.MinimumMinimumLeadMinutes, SocialPublishingOptions.MaximumMinimumLeadMinutes, (o, v) => o.MinimumLeadMinutes = v),
        new(nameof(SocialPublishingOptions.ContainerLeadMinutes), SocialPublishingOptions.MinimumContainerLeadMinutes, SocialPublishingOptions.MaximumContainerLeadMinutes, (o, v) => o.ContainerLeadMinutes = v),
        new(nameof(SocialPublishingOptions.LateStartToleranceMinutes), SocialPublishingOptions.MinimumLateStartToleranceMinutes, SocialPublishingOptions.MaximumLateStartToleranceMinutes, (o, v) => o.LateStartToleranceMinutes = v),
        new(nameof(SocialPublishingOptions.DeliveryWindowMinutes), SocialPublishingOptions.MinimumDeliveryWindowMinutes, SocialPublishingOptions.MaximumDeliveryWindowMinutes, (o, v) => o.DeliveryWindowMinutes = v),
        new(nameof(SocialPublishingOptions.MaxAttempts), SocialPublishingOptions.MinimumMaxAttempts, SocialPublishingOptions.MaximumMaxAttempts, (o, v) => o.MaxAttempts = v),
        new(nameof(SocialPublishingOptions.LeaseMinutes), SocialPublishingOptions.MinimumLeaseMinutes, SocialPublishingOptions.MaximumLeaseMinutes, (o, v) => o.LeaseMinutes = v),
        new(nameof(SocialPublishingOptions.SchedulerPollSeconds), SocialPublishingOptions.MinimumSchedulerPollSeconds, SocialPublishingOptions.MaximumSchedulerPollSeconds, (o, v) => o.SchedulerPollSeconds = v),
        new(nameof(SocialPublishingOptions.PreparedImageRetentionDays), SocialPublishingOptions.MinimumPreparedImageRetentionDays, SocialPublishingOptions.MaximumPreparedImageRetentionDays, (o, v) => o.PreparedImageRetentionDays = v),
        new(nameof(SocialPublishingOptions.PreparedImagePurgeIntervalHours), SocialPublishingOptions.MinimumPreparedImagePurgeIntervalHours, SocialPublishingOptions.MaximumPreparedImagePurgeIntervalHours, (o, v) => o.PreparedImagePurgeIntervalHours = v),
        new(nameof(SocialPublishingOptions.UnresolvedFailureAttentionDays), SocialPublishingOptions.MinimumUnresolvedFailureAttentionDays, SocialPublishingOptions.MaximumUnresolvedFailureAttentionDays, (o, v) => o.UnresolvedFailureAttentionDays = v),
    ];

    private static readonly Gen<string> s_genThumbprint = Gen.Char["0123456789ABCDEF"].Array[40].Select(characters => new string(characters));

    // A position in a range: the two ends are sampled often next to interior values.
    private static readonly Gen<double> s_genFraction = Gen.Frequency(
        (1, Gen.Const(0.0)),
        (1, Gen.Const(1.0)),
        (4, Gen.Double.Unit));

    private static readonly Gen<string> s_genValidZone = Gen.OneOfConst(
        "UTC",
        "America/Los_Angeles",
        "America/New_York",
        "Europe/London");

    private static readonly Gen<string> s_genInvalidZone = Gen.OneOf(
        Gen.OneOfConst(string.Empty, " ", "Pacific Standard Time", "Not/AZone", "Mars/Olympus"),
        Gen.Char["abcdefghijklmnopqrstuvwxyz"].Array[1, 12].Select(characters => new string(characters)));

    private static readonly Gen<int> s_genOutOfRangeWarningDay = Gen.OneOf(
        Gen.Int[int.MinValue, 0],
        Gen.Int[366, int.MaxValue],
        Gen.OneOfConst(0, 366));

    private static readonly Gen<SocialPublishingOptions> s_genValidOptions =
        Gen.Select(
            s_genFraction.Array[s_numericOptions.Length],
            Gen.Int[1, 365].HashSet[0, 5],
            s_genValidZone,
            Gen.Select(Gen.Bool, s_genThumbprint)).Select(
            tuple =>
            {
                (double[] fractions, HashSet<int> warningDays, string zone, (bool, string) enabledAndThumbprint) = tuple;
                (bool publishingEnabled, string thumbprint) = enabledAndThumbprint;
                var options = new SocialPublishingOptions { SchedulingZone = zone, PublishingEnabled = publishingEnabled };
                for (int i = 0; i < s_numericOptions.Length; i++)
                {
                    NumericOption numeric = s_numericOptions[i];
                    int value = numeric.Minimum + (int)Math.Round(fractions[i] * (numeric.Maximum - numeric.Minimum));
                    numeric.Set(options, value);
                }

                options.DataProtection.CertificateExpiryWarningDays = warningDays.ToList();
                options.DataProtection.CertificateThumbprint = thumbprint;
                options.DataProtection.KeyRingPath = KeyRingPath;
                options.FacebookPageId = "1234567890";
                options.Backoff = options.Backoff with { MaxAttempts = options.MaxAttempts };
                return options;
            });

    private static readonly Gen<Violation> s_genNumericViolation =
        Gen.Select(
            Gen.Int[0, s_numericOptions.Length - 1],
            Gen.Bool,
            Gen.Frequency(
                (1, Gen.Const(0)),
                (1, Gen.Const(1)),
                (4, Gen.Int[0, int.MaxValue])),
            Gen.Frequency(
                (1, Gen.Const(0)),
                (1, Gen.Const(1)),
                (4, Gen.Int[0, int.MaxValue]))).Select(
            tuple =>
            {
                (int index, bool below, int belowDistance, int aboveDistance) = tuple;
                NumericOption numeric = s_numericOptions[index];
                long raw = below
                    ? (long)numeric.Minimum - 1 - belowDistance
                    : (long)numeric.Maximum + 1 + aboveDistance;
                int value = (int)Math.Clamp(raw, int.MinValue, int.MaxValue);
                return new Violation(
                    $"{SocialPublishingOptions.SectionName}:{numeric.Name}",
                    options => numeric.Set(options, value),
                    null);
            });

    private static readonly Gen<Violation> s_genWarningDayViolation =
        Gen.Select(Gen.Int[1, 365].HashSet[0, 4], s_genOutOfRangeWarningDay, Gen.Bool, Gen.Int[1, 365]).Select(
            tuple =>
                new Violation(
                    nameof(SocialPublishingDataProtectionOptions.CertificateExpiryWarningDays),
                    options =>
                    {
                        (HashSet<int> others, int outOfRange, bool insertFirst, int duplicate) = tuple;
                        List<int> days = others.ToList();
                        if (insertFirst)
                        {
                            days.Insert(0, outOfRange);
                        }
                        else
                        {
                            days = [duplicate, duplicate];
                        }

                        options.DataProtection.CertificateExpiryWarningDays = days;
                    },
                    null));

    private static readonly Gen<Violation> s_genZoneViolation =
        s_genInvalidZone.Select(
            zone => new Violation(
                nameof(SocialPublishingOptions.SchedulingZone),
                options => options.SchedulingZone = zone,
                null));

    private static readonly Gen<Violation> s_genThumbprintViolation =
        Gen.Select(s_genThumbprint, Gen.Bool, Gen.Bool).Select(
            tuple =>
            {
                (string thumbprint, bool lowerCase, bool spaced) = tuple;
                string tls = lowerCase ? thumbprint.ToLowerInvariant() : thumbprint;
                if (spaced)
                {
                    tls = string.Join(' ', Enumerable.Range(0, tls.Length / 2).Select(i => tls.Substring(i * 2, 2)));
                }

                return new Violation(
                    "DataProtection:CertificateThumbprint",
                    options =>
                    {
                        options.PublishingEnabled = true;
                        options.DataProtection.CertificateThumbprint = thumbprint;
                    },
                    tls);
            });

    private static readonly Gen<Violation> s_genInvisibleThumbprintViolation =
        Gen.Select(s_genThumbprint, Gen.OneOfConst("\u200E", "\u200F", "\u202A", "\u202C", "\uFEFF", " "), Gen.Bool).Select(
            tuple =>
            {
                (string thumbprint, string invisible, bool previous) = tuple;
                string noisy = invisible + thumbprint.ToLowerInvariant() + invisible;
                return previous
                    ? new Violation(
                        "DataProtection:PreviousCertificateThumbprints",
                        options =>
                        {
                            options.DataProtection.CertificateThumbprint = thumbprint;
                            options.DataProtection.PreviousCertificateThumbprints = [noisy];
                        },
                        null)
                    : new Violation(
                        "DataProtection:CertificateThumbprint",
                        options =>
                        {
                            options.PublishingEnabled = true;
                            options.DataProtection.CertificateThumbprint = thumbprint;
                        },
                        noisy);
            });

    private static readonly Gen<Violation> s_genPreviousEqualsTlsViolation =
        Gen.Select(s_genThumbprint, s_genThumbprint).Where(pair => pair.Item1 != pair.Item2).Select(
            pair => new Violation(
                "DataProtection:PreviousCertificateThumbprints",
                options =>
                {
                    options.DataProtection.CertificateThumbprint = pair.Item1;
                    options.DataProtection.PreviousCertificateThumbprints = [pair.Item2];
                },
                pair.Item2));

    private static readonly Gen<Violation> s_genGraphVersionViolation = Gen.OneOfConst(
            "27.0",
            "v27",
            "v27.",
            "V27.0",
            "v27.0.1",
            "v27.0\n",
            "v27.0/../me",
            " v27.0",
            "v-1.0",
            "vx.y")
        .Select(version => new Violation(
            nameof(SocialPublishingOptions.GraphApiVersion),
            options => options.GraphApiVersion = version,
            null));

    private static readonly Gen<Violation> s_genMissingPageIdViolation = Gen.OneOfConst(string.Empty, " ", "\t")
        .Select(pageId => new Violation(
            nameof(SocialPublishingOptions.FacebookPageId),
            options =>
            {
                options.PublishingEnabled = true;
                options.FacebookPageId = pageId;
            },
            null));

    private static readonly Gen<Violation> s_genBackoffAttemptsViolation = Gen.Int[1, 5].Select(delta => new Violation(
        "Backoff:MaxAttempts",
        options => options.Backoff = options.Backoff with { MaxAttempts = options.MaxAttempts + delta },
        null));

    private static readonly Gen<Violation> s_genViolation = Gen.OneOf(
        s_genNumericViolation,
        s_genWarningDayViolation,
        s_genZoneViolation,
        s_genThumbprintViolation,
        s_genInvisibleThumbprintViolation,
        s_genPreviousEqualsTlsViolation,
        s_genGraphVersionViolation,
        s_genMissingPageIdViolation,
        s_genBackoffAttemptsViolation);

    [Fact]
    public void Validate_AnyOptionsWithAllValuesInRange_Succeeds()
    {
        Gen.Select(s_genValidOptions, Gen.Frequency((1, Gen.Const(() => (string?)null)), (3, s_genThumbprint.Select(t => (string?)t)))).Sample(
            sample =>
            {
                (SocialPublishingOptions options, string? tlsThumbprint) = sample;

                // Reject the vanishingly rare generated pair where the two thumbprints are equal.
                if (string.Equals(tlsThumbprint, options.DataProtection.CertificateThumbprint, StringComparison.Ordinal))
                {
                    return true;
                }

                return options.Validate(tlsThumbprint).IsSuccess;
            },
            iter: Iterations);
    }

    [Fact]
    public void Validate_AnyOptionsWithAnOutOfRangeValue_FailsNamingThatOption()
    {
        Gen.Select(s_genValidOptions, s_genViolation).Sample(
            sample =>
            {
                (SocialPublishingOptions options, Violation violation) = sample;
                violation.Apply(options);

                Result result = options.Validate(violation.TlsThumbprint);

                return result.IsFailure
                    && result.Error.Code == ErrorCode.Validation
                    && result.Error.Message.Contains(violation.ExpectedName, StringComparison.Ordinal);
            },
            iter: Iterations);
    }
}
