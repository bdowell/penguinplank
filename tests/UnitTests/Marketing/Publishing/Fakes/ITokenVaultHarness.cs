using PenguinPlank.Application.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>
/// Gives a vault contract test the vault under test and a way to break it. The in-memory fake changes its state; a real
/// implementation changes files and the certificate store on a throwaway host. Test code uses fake tokens only.
/// </summary>
public interface ITokenVaultHarness
{
    /// <summary>Gets the vault under test.</summary>
    ITokenVault Vault { get; }

    /// <summary>Removes the key ring files.</summary>
    void LoseKeyRing();

    /// <summary>Makes the key ring files unreadable.</summary>
    void CorruptKeyRing();

    /// <summary>Takes a backup of the key ring files.</summary>
    /// <returns>An opaque backup.</returns>
    object BackUpKeyRing();

    /// <summary>Restores key ring files from a backup.</summary>
    /// <param name="backup">The backup.</param>
    void RestoreKeyRing(object backup);

    /// <summary>Removes the certificate.</summary>
    void RemoveCertificate();

    /// <summary>Keeps the certificate but removes its private key.</summary>
    void RemovePrivateKey();

    /// <summary>Replaces the certificate with an unrelated one.</summary>
    void UseWrongCertificate();

    /// <summary>Restores the original certificate with its private key.</summary>
    void RestoreCertificate();

    /// <summary>Points the key ring at a location the vault must refuse.</summary>
    void UseInvalidKeyRingLocation();
}
