namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>
/// The state of the token vault, and the reason a vault operation did not succeed. Every value other than
/// <see cref="Healthy"/> means the vault fails closed: no plaintext, no silent key creation, no unhandled exception.
/// </summary>
public enum VaultStatus
{
    /// <summary>First-time setup has not been done. No key ring exists and no installation is recorded. <c>Protect</c> is refused until <c>InitialiseAsync</c> succeeds.</summary>
    NotInitialised = 0,

    /// <summary>The vault is initialised and can protect and unprotect.</summary>
    Healthy = 1,

    /// <summary>The installation exists (an initialisation marker or earlier keys) but the key ring files are missing. They are never recreated silently; the Owner restores them.</summary>
    KeysMissing = 2,

    /// <summary>The key ring files exist but cannot be read or parsed.</summary>
    KeysUnreadable = 3,

    /// <summary>The configured certificate is not available.</summary>
    CertificateMissing = 4,

    /// <summary>The certificate is present but its private key is not available.</summary>
    PrivateKeyMissing = 5,

    /// <summary>The certificate present is not the one that protects the key ring (a wrong or unrelated certificate).</summary>
    CertificateMismatch = 6,

    /// <summary>A stored ciphertext cannot be decrypted (a damaged value or one made under keys that are no longer available).</summary>
    CiphertextUnreadable = 7,

    /// <summary>First-time initialisation was refused because an installation already exists.</summary>
    AlreadyInitialised = 8,

    /// <summary>The key ring location is not acceptable (for example inside the media root or a deployment directory).</summary>
    KeyRingLocationInvalid = 9,
}
