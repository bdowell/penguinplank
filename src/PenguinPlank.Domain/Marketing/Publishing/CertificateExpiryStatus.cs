namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The outcome of evaluating the Data Protection certificate expiry.</summary>
/// <param name="State">The certificate expiry state.</param>
/// <param name="ExpiresAtUtc">The certificate expiry, or <see langword="null"/> when unknown.</param>
/// <param name="CrossedThresholdDays">
/// The smallest configured warning threshold, in days, that the remaining time has reached; <see langword="null"/> when none.
/// </param>
public sealed record CertificateExpiryStatus(
    CertificateExpiryState State,
    DateTimeOffset? ExpiresAtUtc,
    int? CrossedThresholdDays);
