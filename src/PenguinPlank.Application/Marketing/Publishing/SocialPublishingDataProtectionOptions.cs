using System.Globalization;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The nested <c>SocialPublishing:DataProtection</c> settings that identify the dedicated certificate
/// protecting the token vault key ring. The certificate is never the HTTPS certificate.
/// </summary>
public sealed class SocialPublishingDataProtectionOptions
{
    /// <summary>The store location for the certificate: <c>LocalMachine</c>.</summary>
    public const string LocalMachineStoreLocation = "LocalMachine";

    /// <summary>The store location for the certificate: <c>CurrentUser</c>.</summary>
    public const string CurrentUserStoreLocation = "CurrentUser";

    /// <summary>The default certificate store name.</summary>
    public const string DefaultCertificateStoreName = "My";

    /// <summary>The smallest certificate expiry warning threshold, in days.</summary>
    public const int MinimumCertificateExpiryWarningDays = 1;

    /// <summary>The largest certificate expiry warning threshold, in days.</summary>
    public const int MaximumCertificateExpiryWarningDays = 365;

    /// <summary>The thumbprint of the current Data Protection certificate. Empty until configured.</summary>
    public string CertificateThumbprint { get; set; } = string.Empty;

    /// <summary>The certificate store location. Defaults to <c>LocalMachine</c>.</summary>
    public string CertificateStoreLocation { get; set; } = LocalMachineStoreLocation;

    /// <summary>The certificate store name. Defaults to <c>My</c>.</summary>
    public string CertificateStoreName { get; set; } = DefaultCertificateStoreName;

    /// <summary>Thumbprints of earlier certificates that can still unprotect older keys.</summary>
    public IList<string> PreviousCertificateThumbprints { get; set; } = [];

    /// <summary>Days before certificate expiry at which a warning appears, one per threshold. Each value 1 to 365 and distinct.</summary>
    public IList<int> CertificateExpiryWarningDays { get; set; } = [60, 30, 7];

    /// <summary>The key ring directory, outside the database and source control. Empty until configured.</summary>
    public string KeyRingPath { get; set; } = string.Empty;

    /// <summary>The Data Protection application name.</summary>
    public string ApplicationName { get; set; } = SocialPublishingOptions.DefaultDataProtectionApplicationName;

    /// <summary>Checks the certificate settings.</summary>
    /// <param name="publishingEnabled">When true, the thumbprint and key ring path are required.</param>
    /// <param name="tlsCertificateThumbprint">The configured HTTPS certificate thumbprint, if any.</param>
    /// <returns>Success, or a validation failure naming the failing option.</returns>
    public Result Validate(bool publishingEnabled, string? tlsCertificateThumbprint)
    {
        const string prefix = nameof(SocialPublishingOptions.DataProtection) + ":";

        if (publishingEnabled && string.IsNullOrWhiteSpace(CertificateThumbprint))
        {
            return SocialPublishingOptions.Fail(
                prefix + nameof(CertificateThumbprint),
                "is required when PublishingEnabled is true.");
        }

        if (publishingEnabled && string.IsNullOrWhiteSpace(KeyRingPath))
        {
            return SocialPublishingOptions.Fail(
                prefix + nameof(KeyRingPath),
                "is required when PublishingEnabled is true.");
        }

        if (!string.IsNullOrWhiteSpace(tlsCertificateThumbprint)
            && string.Equals(
                Normalize(CertificateThumbprint),
                Normalize(tlsCertificateThumbprint),
                StringComparison.Ordinal))
        {
            return SocialPublishingOptions.Fail(
                prefix + nameof(CertificateThumbprint),
                "must not equal the HTTPS certificate thumbprint.");
        }

        if (CertificateStoreLocation is not (LocalMachineStoreLocation or CurrentUserStoreLocation))
        {
            return SocialPublishingOptions.Fail(
                prefix + nameof(CertificateStoreLocation),
                $"must be {LocalMachineStoreLocation} or {CurrentUserStoreLocation}.");
        }

        if (string.IsNullOrWhiteSpace(CertificateStoreName))
        {
            return SocialPublishingOptions.Fail(prefix + nameof(CertificateStoreName), "is required.");
        }

        if (string.IsNullOrWhiteSpace(ApplicationName))
        {
            return SocialPublishingOptions.Fail(prefix + nameof(ApplicationName), "is required.");
        }

        if (PreviousCertificateThumbprints is null || PreviousCertificateThumbprints.Any(string.IsNullOrWhiteSpace))
        {
            return SocialPublishingOptions.Fail(
                prefix + nameof(PreviousCertificateThumbprints),
                "must not contain an empty thumbprint.");
        }

        return ValidateWarningDays(prefix + nameof(CertificateExpiryWarningDays));
    }

    private static string Normalize(string thumbprint) =>
        thumbprint.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    private Result ValidateWarningDays(string option)
    {
        if (CertificateExpiryWarningDays is null)
        {
            return SocialPublishingOptions.Fail(option, "must be present.");
        }

        foreach (int days in CertificateExpiryWarningDays)
        {
            if (days < MinimumCertificateExpiryWarningDays || days > MaximumCertificateExpiryWarningDays)
            {
                return SocialPublishingOptions.Fail(
                    option,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"values must be between {MinimumCertificateExpiryWarningDays} and {MaximumCertificateExpiryWarningDays}."));
            }
        }

        return CertificateExpiryWarningDays.Distinct().Count() != CertificateExpiryWarningDays.Count
            ? SocialPublishingOptions.Fail(option, "values must be distinct.")
            : Result.Success();
    }
}
