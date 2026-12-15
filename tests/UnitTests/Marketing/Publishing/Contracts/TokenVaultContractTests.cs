using System.Text;
using PenguinPlank.Application.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Fakes;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>
/// The behavior every <see cref="ITokenVault"/> must have: explicit first-time initialisation and a closed failure for
/// every missing or unreadable part. All tokens are fabricated.
/// </summary>
public abstract class TokenVaultContractTests
{
    private const string FakeToken = "FAKE-META-USER-TOKEN-0123456789ABCDEF";

    protected abstract ITokenVaultHarness CreateHarness();

    [Fact]
    public async Task CheckHealthAsync_NewInstallation_IsNotInitialisedAsync()
    {
        ITokenVaultHarness harness = CreateHarness();

        VaultHealth health = await harness.Vault.CheckHealthAsync(CancellationToken.None);

        Assert.Equal(VaultStatus.NotInitialised, health.Status);
        Assert.False(health.IsHealthy);
    }

    [Fact]
    public async Task ProtectAsync_NotInitialised_IsRefusedAndDoesNotInitialiseSilentlyAsync()
    {
        ITokenVaultHarness harness = CreateHarness();

        VaultResult<ProtectedToken> result = await harness.Vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(VaultStatus.NotInitialised, result.Status);
        Assert.Throws<InvalidOperationException>(() => result.Value);
        Assert.Equal(VaultStatus.NotInitialised, (await harness.Vault.CheckHealthAsync(CancellationToken.None)).Status);
    }

    [Fact]
    public async Task InitialiseAsync_ThenProtectAndUnprotect_RoundTripsAndCiphertextHidesThePlaintextAsync()
    {
        ITokenVaultHarness harness = CreateHarness();
        Assert.True((await harness.Vault.InitialiseAsync(CancellationToken.None)).Succeeded);

        VaultResult<ProtectedToken> protectedResult = await harness.Vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None);
        VaultResult<SecretToken> unprotected = await harness.Vault.UnprotectAsync(protectedResult.Value, CancellationToken.None);

        Assert.Equal(FakeToken, unprotected.Value.Reveal());
        Assert.DoesNotContain(FakeToken, Encoding.UTF8.GetString(protectedResult.Value.ToArray()), StringComparison.Ordinal);
        Assert.True((await harness.Vault.CheckHealthAsync(CancellationToken.None)).IsHealthy);
    }

    [Fact]
    public async Task InitialiseAsync_CalledTwice_IsRefusedAndExistingCiphertextStillReadsAsync()
    {
        ITokenVaultHarness harness = CreateHarness();
        Assert.True((await harness.Vault.InitialiseAsync(CancellationToken.None)).Succeeded);
        ProtectedToken stored = (await harness.Vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None)).Value;

        VaultResult second = await harness.Vault.InitialiseAsync(CancellationToken.None);

        Assert.Equal(VaultStatus.AlreadyInitialised, second.Status);
        Assert.Equal(FakeToken, (await harness.Vault.UnprotectAsync(stored, CancellationToken.None)).Value.Reveal());
    }

    [Fact]
    public async Task InitialiseAsync_ConcurrentCalls_ExactlyOneSucceedsAndTheRestAreAlreadyInitialisedAsync()
    {
        ITokenVaultHarness harness = CreateHarness();

        VaultResult[] results = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => Task.Run(() => harness.Vault.InitialiseAsync(CancellationToken.None))));

        Assert.Single(results, result => result.Succeeded);
        Assert.All(results.Where(result => !result.Succeeded), result => Assert.Equal(VaultStatus.AlreadyInitialised, result.Status));
        ProtectedToken stored = (await harness.Vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None)).Value;
        Assert.Equal(FakeToken, (await harness.Vault.UnprotectAsync(stored, CancellationToken.None)).Value.Reveal());
    }

    [Fact]
    public async Task MissingKeysAfterInitialisation_FailClosedAndNeverRecreateTheKeyRingAsync()
    {
        ITokenVaultHarness harness = CreateHarness();
        Assert.True((await harness.Vault.InitialiseAsync(CancellationToken.None)).Succeeded);
        ProtectedToken stored = (await harness.Vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None)).Value;
        object backup = harness.BackUpKeyRing();
        harness.LoseKeyRing();

        VaultHealth health = await harness.Vault.CheckHealthAsync(CancellationToken.None);
        VaultResult<ProtectedToken> protect = await harness.Vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None);
        VaultResult<SecretToken> unprotect = await harness.Vault.UnprotectAsync(stored, CancellationToken.None);
        VaultResult reinitialise = await harness.Vault.InitialiseAsync(CancellationToken.None);

        Assert.Equal(VaultStatus.KeysMissing, health.Status);
        Assert.Equal(VaultStatus.KeysMissing, protect.Status);
        Assert.Equal(VaultStatus.KeysMissing, unprotect.Status);
        Assert.Equal(VaultStatus.AlreadyInitialised, reinitialise.Status);
        Assert.Equal(VaultStatus.KeysMissing, (await harness.Vault.CheckHealthAsync(CancellationToken.None)).Status);

        harness.RestoreKeyRing(backup);
        Assert.Equal(FakeToken, (await harness.Vault.UnprotectAsync(stored, CancellationToken.None)).Value.Reveal());
    }

    [Fact]
    public async Task UnreadableKeys_FailClosedWithKeysUnreadableAsync()
    {
        ITokenVaultHarness harness = CreateHarness();
        Assert.True((await harness.Vault.InitialiseAsync(CancellationToken.None)).Succeeded);
        harness.CorruptKeyRing();

        VaultHealth health = await harness.Vault.CheckHealthAsync(CancellationToken.None);
        VaultResult<ProtectedToken> protect = await harness.Vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None);

        Assert.Equal(VaultStatus.KeysUnreadable, health.Status);
        Assert.Equal(VaultStatus.KeysUnreadable, protect.Status);
    }

    [Fact]
    public async Task CertificateProblems_AreReportedBySpecificStatusAndRecoverWhenRestoredAsync()
    {
        ITokenVaultHarness harness = CreateHarness();
        Assert.True((await harness.Vault.InitialiseAsync(CancellationToken.None)).Succeeded);
        ProtectedToken stored = (await harness.Vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None)).Value;

        harness.RemoveCertificate();
        VaultHealth missing = await harness.Vault.CheckHealthAsync(CancellationToken.None);
        harness.RemovePrivateKey();
        VaultHealth noPrivateKey = await harness.Vault.CheckHealthAsync(CancellationToken.None);
        harness.UseWrongCertificate();
        VaultHealth wrong = await harness.Vault.CheckHealthAsync(CancellationToken.None);
        VaultResult<SecretToken> whileWrong = await harness.Vault.UnprotectAsync(stored, CancellationToken.None);
        harness.RestoreCertificate();

        Assert.Equal(VaultStatus.CertificateMissing, missing.Status);
        Assert.Equal(VaultStatus.PrivateKeyMissing, noPrivateKey.Status);
        Assert.Equal(VaultStatus.CertificateMismatch, wrong.Status);
        Assert.Equal(VaultStatus.CertificateMismatch, whileWrong.Status);
        Assert.Equal(FakeToken, (await harness.Vault.UnprotectAsync(stored, CancellationToken.None)).Value.Reveal());
    }

    [Fact]
    public async Task UnprotectAsync_DamagedOrForeignCiphertext_ReturnsCiphertextUnreadableWithoutThrowingAsync()
    {
        ITokenVaultHarness harness = CreateHarness();
        Assert.True((await harness.Vault.InitialiseAsync(CancellationToken.None)).Succeeded);
        ProtectedToken good = (await harness.Vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None)).Value;
        byte[] damaged = good.ToArray();
        damaged[^1] ^= 0xFF;

        VaultResult<SecretToken> garbage = await harness.Vault.UnprotectAsync(new ProtectedToken(new byte[] { 1, 2, 3, 4 }), CancellationToken.None);
        VaultResult<SecretToken> tampered = await harness.Vault.UnprotectAsync(new ProtectedToken(damaged), CancellationToken.None);

        Assert.Equal(VaultStatus.CiphertextUnreadable, garbage.Status);
        Assert.Equal(VaultStatus.CiphertextUnreadable, tampered.Status);
    }

    [Fact]
    public async Task InitialiseAsync_CertificateMissingOrLocationInvalid_IsRefusedAndStaysNotInitialisedAsync()
    {
        ITokenVaultHarness missingCertificate = CreateHarness();
        missingCertificate.RemoveCertificate();
        ITokenVaultHarness badLocation = CreateHarness();
        badLocation.UseInvalidKeyRingLocation();

        VaultResult first = await missingCertificate.Vault.InitialiseAsync(CancellationToken.None);
        VaultResult second = await badLocation.Vault.InitialiseAsync(CancellationToken.None);

        Assert.Equal(VaultStatus.CertificateMissing, first.Status);
        Assert.Equal(VaultStatus.KeyRingLocationInvalid, second.Status);
        Assert.Equal(VaultStatus.NotInitialised, (await missingCertificate.Vault.CheckHealthAsync(CancellationToken.None)).Status);
        Assert.Equal(VaultStatus.NotInitialised, (await badLocation.Vault.CheckHealthAsync(CancellationToken.None)).Status);
    }

    [Fact]
    public async Task CheckHealthAsync_Initialised_ReportsTheCertificateExpiryAsync()
    {
        ITokenVaultHarness harness = CreateHarness();
        Assert.True((await harness.Vault.InitialiseAsync(CancellationToken.None)).Succeeded);

        VaultHealth health = await harness.Vault.CheckHealthAsync(CancellationToken.None);

        Assert.NotNull(health.CertificateExpiresAtUtc);
    }

    [Fact]
    public async Task ProtectAsync_CancelledToken_ThrowsOperationCanceledAsync()
    {
        ITokenVaultHarness harness = CreateHarness();
        Assert.True((await harness.Vault.InitialiseAsync(CancellationToken.None)).Succeeded);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Vault.ProtectAsync(new SecretToken(FakeToken), cancelled.Token));
    }
}
