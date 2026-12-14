namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// Evaluates the Data Protection certificate expiry against configured warning days. These days are independent of the
/// Meta token warning and renewal windows used by <see cref="TokenExpiryPolicy"/>.
/// </summary>
public static class CertificateExpiryPolicy
{
    /// <summary>Evaluates which warning threshold, if any, the certificate has crossed.</summary>
    /// <param name="expiresAtUtc">The certificate expiry, or <see langword="null"/> when unknown.</param>
    /// <param name="now">The current instant.</param>
    /// <param name="warningDays">The configured warning thresholds in days. Each must be positive; duplicates and order are ignored.</param>
    /// <returns>
    /// Unknown without an expiry; Expired when the expiry instant has been reached; Warning with the smallest threshold whose
    /// time before expiry has been reached (a remaining time exactly equal to a threshold has crossed it); otherwise Valid.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="warningDays"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A threshold is zero or negative.</exception>
    public static CertificateExpiryStatus Evaluate(DateTimeOffset? expiresAtUtc, DateTimeOffset now, IReadOnlyCollection<int> warningDays)
    {
        ArgumentNullException.ThrowIfNull(warningDays);
        foreach (int days in warningDays)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(days, 0, nameof(warningDays));
        }

        if (expiresAtUtc is not { } expiry)
        {
            return new CertificateExpiryStatus(CertificateExpiryState.Unknown, null, null);
        }

        TimeSpan remaining = expiry - now;
        if (remaining <= TimeSpan.Zero)
        {
            return new CertificateExpiryStatus(CertificateExpiryState.Expired, expiry, null);
        }

        int? crossed = null;
        foreach (int days in warningDays)
        {
            if (remaining <= TimeSpan.FromDays(days) && (crossed is null || days < crossed))
            {
                crossed = days;
            }
        }

        return crossed is null
            ? new CertificateExpiryStatus(CertificateExpiryState.Valid, expiry, null)
            : new CertificateExpiryStatus(CertificateExpiryState.Warning, expiry, crossed);
    }
}
