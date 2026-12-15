using System.Text;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Fakes;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>The behavior every <see cref="IMetaConnectionStore"/> must have: a ciphertext-free view and a single current connection.</summary>
public abstract class MetaConnectionStoreContractTests
{
    private const string FakeToken = "FAKE-META-USER-TOKEN-0123456789ABCDEF";
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    protected abstract IPublishingStoreHarness CreateHarness();

    [Fact]
    public async Task SaveCurrentAsync_WithTokens_ViewShowsFlagsAndNeverCiphertextAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        var vault = new FakeTokenVault(s_now.AddYears(3));
        Assert.True((await vault.InitialiseAsync(CancellationToken.None)).Succeeded);
        ProtectedToken userToken = (await vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None)).Value;
        NewMetaConnection connection = Connection(userToken);

        MetaConnectionView view = await harness.Connections.SaveCurrentAsync(connection, s_now, CancellationToken.None);

        Assert.True(view.HasUserToken);
        Assert.False(view.HasPageToken);
        Assert.Equal("CDEF", view.TokenLastFour);
        Assert.DoesNotContain(typeof(MetaConnectionView).GetProperties(), property => property.PropertyType == typeof(ProtectedToken) || property.PropertyType == typeof(byte[]));
        ProtectedToken? stored = await harness.Connections.GetTokenCiphertextAsync(connection.ConnectionId, MetaTokenKind.User, CancellationToken.None);
        Assert.Equal(userToken.ToArray(), stored!.ToArray());
        Assert.DoesNotContain(FakeToken, Encoding.UTF8.GetString(stored.ToArray()), StringComparison.Ordinal);
        Assert.Null(await harness.Connections.GetTokenCiphertextAsync(connection.ConnectionId, MetaTokenKind.Page, CancellationToken.None));
    }

    [Fact]
    public async Task SaveCurrentAsync_SecondConnection_ReplacesTheCurrentOneAndClearsItsCiphertextAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        var vault = new FakeTokenVault(s_now.AddYears(3));
        Assert.True((await vault.InitialiseAsync(CancellationToken.None)).Succeeded);
        NewMetaConnection first = Connection((await vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None)).Value);
        NewMetaConnection second = Connection((await vault.ProtectAsync(new SecretToken(FakeToken + "2"), CancellationToken.None)).Value);
        await harness.Connections.SaveCurrentAsync(first, s_now, CancellationToken.None);

        await harness.Connections.SaveCurrentAsync(second, s_now.AddMinutes(1), CancellationToken.None);

        MetaConnectionView current = Assert.IsType<MetaConnectionView>(await harness.Connections.GetCurrentAsync(CancellationToken.None));
        Assert.Equal(second.ConnectionId, current.ConnectionId);
        Assert.Null(await harness.Connections.GetTokenCiphertextAsync(first.ConnectionId, MetaTokenKind.User, CancellationToken.None));
        Assert.Equal(StoreWriteStatus.NotFound, (await harness.Connections.SetStateAsync(first.ConnectionId, PublishingPlatform.Facebook, ConnectionState.NeedsRenewal, s_now, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task SetStateAsync_AndConfirmations_AreVisibleInTheViewAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        NewMetaConnection connection = Connection(null);
        await harness.Connections.SaveCurrentAsync(connection, s_now, CancellationToken.None);
        var confirmations = new OwnerConfirmations(s_now, s_now, null);

        Assert.True((await harness.Connections.SetStateAsync(connection.ConnectionId, PublishingPlatform.Instagram, ConnectionState.NeedsRenewal, s_now, CancellationToken.None)).IsOk);
        Assert.True((await harness.Connections.RecordTokenInvalidatedAsync(connection.ConnectionId, s_now.AddMinutes(1), CancellationToken.None)).IsOk);
        Assert.True((await harness.Connections.RecordConfirmationsAsync(connection.ConnectionId, confirmations, s_now, CancellationToken.None)).IsOk);

        MetaConnectionView view = Assert.IsType<MetaConnectionView>(await harness.Connections.GetCurrentAsync(CancellationToken.None));
        Assert.Equal(ConnectionState.Active, view.FacebookState);
        Assert.Equal(ConnectionState.NeedsRenewal, view.InstagramState);
        Assert.Equal(s_now.AddMinutes(1), view.TokenInvalidatedAtUtc);
        Assert.Equal(confirmations, view.Confirmations);
    }

    [Fact]
    public async Task ClearTokensAsync_RemovesBothCiphertextsAndTheFlagsAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        var vault = new FakeTokenVault(s_now.AddYears(3));
        Assert.True((await vault.InitialiseAsync(CancellationToken.None)).Succeeded);
        NewMetaConnection connection = Connection((await vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None)).Value);
        await harness.Connections.SaveCurrentAsync(connection, s_now, CancellationToken.None);

        Assert.True((await harness.Connections.ClearTokensAsync(connection.ConnectionId, s_now, CancellationToken.None)).IsOk);

        MetaConnectionView view = Assert.IsType<MetaConnectionView>(await harness.Connections.GetCurrentAsync(CancellationToken.None));
        Assert.False(view.HasUserToken);
        Assert.Null(await harness.Connections.GetTokenCiphertextAsync(connection.ConnectionId, MetaTokenKind.User, CancellationToken.None));
    }

    [Fact]
    public async Task SetStateAsync_BothPlatformsNotConnected_ClearsBothCiphertextsInTheSameWriteAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        var vault = new FakeTokenVault(s_now.AddYears(3));
        Assert.True((await vault.InitialiseAsync(CancellationToken.None)).Succeeded);
        ProtectedToken user = (await vault.ProtectAsync(new SecretToken(FakeToken), CancellationToken.None)).Value;
        ProtectedToken page = (await vault.ProtectAsync(new SecretToken(FakeToken + "-page"), CancellationToken.None)).Value;
        NewMetaConnection connection = Connection(user) with { PageToken = page };
        await harness.Connections.SaveCurrentAsync(connection, s_now, CancellationToken.None);

        StoreWriteResult facebookOnly = await harness.Connections.SetStateAsync(connection.ConnectionId, PublishingPlatform.Facebook, ConnectionState.NotConnected, s_now, CancellationToken.None);
        MetaConnectionView afterOne = Assert.IsType<MetaConnectionView>(await harness.Connections.GetCurrentAsync(CancellationToken.None));
        StoreWriteResult both = await harness.Connections.SetStateAsync(connection.ConnectionId, PublishingPlatform.Instagram, ConnectionState.NotConnected, s_now, CancellationToken.None);
        MetaConnectionView afterBoth = Assert.IsType<MetaConnectionView>(await harness.Connections.GetCurrentAsync(CancellationToken.None));

        Assert.True(facebookOnly.IsOk);
        Assert.True(afterOne.HasUserToken);
        Assert.True(afterOne.HasPageToken);
        Assert.True(both.IsOk);
        Assert.False(afterBoth.HasUserToken);
        Assert.False(afterBoth.HasPageToken);
        Assert.Equal(ConnectionState.NotConnected, afterBoth.FacebookState);
        Assert.Equal(ConnectionState.NotConnected, afterBoth.InstagramState);
        Assert.Null(await harness.Connections.GetTokenCiphertextAsync(connection.ConnectionId, MetaTokenKind.User, CancellationToken.None));
        Assert.Null(await harness.Connections.GetTokenCiphertextAsync(connection.ConnectionId, MetaTokenKind.Page, CancellationToken.None));
    }
    private static NewMetaConnection Connection(ProtectedToken? userToken) =>
        new(
            Guid.NewGuid(),
            MetaRoute.FacebookLogin,
            ConnectionState.Active,
            ConnectionState.Active,
            ["pages_manage_posts", "instagram_content_publish"],
            "long-lived",
            s_now,
            s_now.AddDays(60),
            null,
            userToken,
            null,
            userToken is null ? null : "CDEF",
            "fake-page-100",
            "fake-ig-200");
}
