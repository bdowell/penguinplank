namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The result of a vault health check. It reports which part is wrong and the certificate expiry date. It never
/// carries plaintext, ciphertext or a path.
/// </summary>
/// <param name="Status">The vault state.</param>
/// <param name="CertificateExpiresAtUtc">The expiry of the current Data Protection certificate when it could be read; otherwise <see langword="null"/>.</param>
public sealed record VaultHealth(VaultStatus Status, DateTimeOffset? CertificateExpiresAtUtc)
{
    /// <summary>Gets a value indicating whether the vault can protect and unprotect.</summary>
    public bool IsHealthy => Status == VaultStatus.Healthy;
}
