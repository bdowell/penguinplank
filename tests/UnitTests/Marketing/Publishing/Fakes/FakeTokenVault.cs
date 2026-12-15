using System.Security.Cryptography;
using PenguinPlank.Application.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>
/// A fake <see cref="ITokenVault"/> for tests, using fabricated tokens only. It models explicit first-time
/// initialisation and fails closed: it never recreates a missing key ring, never returns plaintext for an unusable
/// installation, and reports which part is wrong. Its key ring is an in-memory set of random AES keys, so ciphertext
/// does not contain the plaintext. It is not a security implementation.
/// </summary>
public sealed class FakeTokenVault : ITokenVault, ITokenVaultHarness
{
    private const int KeyIdLength = 16;
    private const int KeyLength = 32;
    private const int NonceLength = 12;
    private const int TagLength = 16;

    private readonly object _sync = new();
    private Dictionary<Guid, byte[]> _keyRing = [];
    private KeyRingCondition _keyRingCondition = KeyRingCondition.Absent;
    private bool _marker;
    private CertificateCondition _certificate = CertificateCondition.Present;
    private bool _keyRingLocationValid = true;
    private readonly DateTimeOffset _certificateExpiresAtUtc;

    /// <summary>Creates a vault whose certificate expires at the given instant.</summary>
    /// <param name="certificateExpiresAtUtc">The fake certificate expiry.</param>
    public FakeTokenVault(DateTimeOffset certificateExpiresAtUtc)
    {
        _certificateExpiresAtUtc = certificateExpiresAtUtc;
    }

    private enum KeyRingCondition
    {
        Absent,
        Present,
        Corrupt,
    }

    private enum CertificateCondition
    {
        Present,
        Missing,
        NoPrivateKey,
        Wrong,
    }

    /// <inheritdoc />
    public ITokenVault Vault => this;

    /// <inheritdoc />
    public Task<VaultHealth> CheckHealthAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            VaultStatus status = CurrentStatus();
            DateTimeOffset? expiry = _certificate == CertificateCondition.Missing ? null : _certificateExpiresAtUtc;
            return Task.FromResult(new VaultHealth(status, expiry));
        }
    }

    /// <inheritdoc />
    public Task<VaultResult> InitialiseAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            if (IsInstalled())
            {
                return Task.FromResult(VaultResult.Fail(VaultStatus.AlreadyInitialised));
            }

            VaultStatus? prerequisite = CertificateStatus();
            if (prerequisite is { } missing)
            {
                return Task.FromResult(VaultResult.Fail(missing));
            }

            if (!_keyRingLocationValid)
            {
                return Task.FromResult(VaultResult.Fail(VaultStatus.KeyRingLocationInvalid));
            }

            _keyRing = new Dictionary<Guid, byte[]> { [Guid.NewGuid()] = RandomNumberGenerator.GetBytes(KeyLength) };
            _keyRingCondition = KeyRingCondition.Present;
            _marker = true;
            return Task.FromResult(VaultResult.Ok());
        }
    }

    /// <inheritdoc />
    public Task<VaultResult<ProtectedToken>> ProtectAsync(SecretToken token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            VaultStatus status = CurrentStatus();
            if (status != VaultStatus.Healthy)
            {
                return Task.FromResult(VaultResult.Fail<ProtectedToken>(status));
            }

            KeyValuePair<Guid, byte[]> key = _keyRing.Last();
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceLength);
            byte[] plain = System.Text.Encoding.UTF8.GetBytes(token.Reveal());
            byte[] cipher = new byte[plain.Length];
            byte[] tag = new byte[TagLength];
            using var aes = new AesGcm(key.Value, TagLength);
            aes.Encrypt(nonce, plain, cipher, tag);
            byte[] output = [.. key.Key.ToByteArray(), .. nonce, .. tag, .. cipher];
            return Task.FromResult(VaultResult.Ok(new ProtectedToken(output)));
        }
    }

    /// <inheritdoc />
    public Task<VaultResult<SecretToken>> UnprotectAsync(ProtectedToken protectedToken, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(protectedToken);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            VaultStatus status = CurrentStatus();
            if (status != VaultStatus.Healthy)
            {
                return Task.FromResult(VaultResult.Fail<SecretToken>(status));
            }

            byte[] data = protectedToken.ToArray();
            if (data.Length <= KeyIdLength + NonceLength + TagLength
                || !_keyRing.TryGetValue(new Guid(data.AsSpan(0, KeyIdLength)), out byte[]? key))
            {
                return Task.FromResult(VaultResult.Fail<SecretToken>(VaultStatus.CiphertextUnreadable));
            }

            ReadOnlySpan<byte> nonce = data.AsSpan(KeyIdLength, NonceLength);
            ReadOnlySpan<byte> tag = data.AsSpan(KeyIdLength + NonceLength, TagLength);
            ReadOnlySpan<byte> cipher = data.AsSpan(KeyIdLength + NonceLength + TagLength);
            byte[] plain = new byte[cipher.Length];
            try
            {
                using var aes = new AesGcm(key, TagLength);
                aes.Decrypt(nonce, cipher, tag, plain);
            }
            catch (CryptographicException)
            {
                return Task.FromResult(VaultResult.Fail<SecretToken>(VaultStatus.CiphertextUnreadable));
            }

            return Task.FromResult(VaultResult.Ok(new SecretToken(System.Text.Encoding.UTF8.GetString(plain))));
        }
    }

    /// <inheritdoc />
    public void LoseKeyRing()
    {
        lock (_sync)
        {
            _keyRing = [];
            _keyRingCondition = KeyRingCondition.Absent;
        }
    }

    /// <inheritdoc />
    public void CorruptKeyRing()
    {
        lock (_sync)
        {
            _keyRingCondition = KeyRingCondition.Corrupt;
        }
    }

    /// <inheritdoc />
    public object BackUpKeyRing()
    {
        lock (_sync)
        {
            return new Dictionary<Guid, byte[]>(_keyRing);
        }
    }

    /// <inheritdoc />
    public void RestoreKeyRing(object backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        lock (_sync)
        {
            _keyRing = new Dictionary<Guid, byte[]>((Dictionary<Guid, byte[]>)backup);
            _keyRingCondition = _keyRing.Count > 0 ? KeyRingCondition.Present : KeyRingCondition.Absent;
        }
    }

    /// <inheritdoc />
    public void RemoveCertificate()
    {
        lock (_sync)
        {
            _certificate = CertificateCondition.Missing;
        }
    }

    /// <inheritdoc />
    public void RemovePrivateKey()
    {
        lock (_sync)
        {
            _certificate = CertificateCondition.NoPrivateKey;
        }
    }

    /// <inheritdoc />
    public void UseWrongCertificate()
    {
        lock (_sync)
        {
            _certificate = CertificateCondition.Wrong;
        }
    }

    /// <inheritdoc />
    public void RestoreCertificate()
    {
        lock (_sync)
        {
            _certificate = CertificateCondition.Present;
        }
    }

    /// <inheritdoc />
    public void UseInvalidKeyRingLocation()
    {
        lock (_sync)
        {
            _keyRingLocationValid = false;
        }
    }

    private bool IsInstalled() => _marker || _keyRingCondition != KeyRingCondition.Absent;

    private VaultStatus? CertificateStatus() =>
        _certificate switch
        {
            CertificateCondition.Missing => VaultStatus.CertificateMissing,
            CertificateCondition.NoPrivateKey => VaultStatus.PrivateKeyMissing,
            CertificateCondition.Wrong => VaultStatus.CertificateMismatch,
            _ => null,
        };

    private VaultStatus CurrentStatus()
    {
        if (!IsInstalled())
        {
            return VaultStatus.NotInitialised;
        }

        if (CertificateStatus() is { } certificateProblem)
        {
            return certificateProblem;
        }

        return _keyRingCondition switch
        {
            KeyRingCondition.Absent => VaultStatus.KeysMissing,
            KeyRingCondition.Corrupt => VaultStatus.KeysUnreadable,
            _ => VaultStatus.Healthy,
        };
    }
}
