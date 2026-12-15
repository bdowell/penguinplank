namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The boundary for protecting and unprotecting Meta tokens. Application code depends only on this interface, not on
/// the key-protection mechanism. No Data Protection, certificate, path or HTTP type appears here.
/// </summary>
/// <remarks>
/// <para>
/// The vault fails closed. It returns a typed <see cref="VaultStatus"/> for every unavailable-key case and never
/// returns plaintext, falls back to an unencrypted value, creates a replacement key ring silently, or throws for an
/// expected failure.
/// </para>
/// <para>
/// First-time setup is explicit: until <see cref="InitialiseAsync"/> succeeds, <see cref="ProtectAsync"/> is refused
/// with <see cref="VaultStatus.NotInitialised"/>. An installation exists when an initialisation marker or earlier key
/// files exist. An installation with missing or unreadable keys is never re-initialised: the marker alone never permits
/// replacing a missing key ring, so protection stays refused with <see cref="VaultStatus.KeysMissing"/> until the Owner
/// restores the Key_Recovery_Set.
/// </para>
/// </remarks>
public interface ITokenVault
{
    /// <summary>
    /// Reports the vault state and the certificate expiry. It probes the key ring and certificate without returning
    /// plaintext and distinguishes a missing key ring from a missing certificate, private key or wrong certificate.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The health.</returns>
    Task<VaultHealth> CheckHealthAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Performs first-time setup. Refused with <see cref="VaultStatus.AlreadyInitialised"/> when an installation
    /// already exists, including one whose keys are missing or unreadable; and with the matching status when the
    /// certificate or key ring location is not usable.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or the reason it was refused.</returns>
    Task<VaultResult> InitialiseAsync(CancellationToken cancellationToken);

    /// <summary>Encrypts a secret. Refused unless the vault is healthy.</summary>
    /// <param name="token">The secret.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The ciphertext, or the reason it was refused.</returns>
    Task<VaultResult<ProtectedToken>> ProtectAsync(SecretToken token, CancellationToken cancellationToken);

    /// <summary>
    /// Decrypts a ciphertext for a server-side caller. A ciphertext that cannot be decrypted returns a failure status,
    /// never an exception and never partial plaintext.
    /// </summary>
    /// <param name="protectedToken">The ciphertext.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The secret, or the reason it could not be read.</returns>
    Task<VaultResult<SecretToken>> UnprotectAsync(ProtectedToken protectedToken, CancellationToken cancellationToken);
}
