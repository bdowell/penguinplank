using Microsoft.Data.SqlClient;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Contracts;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// Meta connection disconnection and ciphertext clearing, and the single-current-connection index under concurrent saves, against
/// SQL Server. The ciphertext values are fake opaque bytes; no credential and no vault is involved.
/// </summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingConnectionTests(PublishingStoreDatabase database)
{
    private const int CheckConstraintViolation = 547;
    private const string NoCiphertextCheck = "CK_MetaConnections_NotConnectedHasNoCiphertext";
    private const string CurrentRowSql = "SELECT CONCAT([FacebookState], '|', [InstagramState], '|', IIF([UserTokenCiphertext] IS NULL, 'null', 'set'), '|', IIF([PageTokenCiphertext] IS NULL, 'null', 'set')) FROM [MetaConnections] WHERE [Id] = @id";
    private const string ViolatingRowsSql = "SELECT COUNT(*) FROM [MetaConnections] WHERE [FacebookState] = 'NotConnected' AND [InstagramState] = 'NotConnected' AND ([UserTokenCiphertext] IS NOT NULL OR [PageTokenCiphertext] IS NOT NULL)";
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    [Fact]
    public async Task SetStateAsync_LastPlatformDisconnected_ClearsBothCiphertextsInOneUpdateWithNoObservableIntermediateStateAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var raw = new PublishingDb(database.ConnectionString);
        NewMetaConnection connection = await SaveWithBothTokensAsync(setup);
        Assert.True((await setup.Connections.SetStateAsync(connection.ConnectionId, PublishingPlatform.Facebook, ConnectionState.NotConnected, s_now, CancellationToken.None)).IsOk);
        var probe = new CommandProbe();
        string? seenInsideTheTransaction = null;
        probe.RunBefore(
            CommandProbe.UpdateOf("MetaConnections"),
            async () => seenInsideTheTransaction = await raw.ScalarAsync<string>(CurrentRowSql, new SqlParameter("@id", connection.ConnectionId)));
        SqlPublishingStoreHarness observed = database.CreateHarness(probe);

        StoreWriteResult result = await observed.Connections.SetStateAsync(connection.ConnectionId, PublishingPlatform.Instagram, ConnectionState.NotConnected, s_now.AddMinutes(1), CancellationToken.None);

        Assert.True(result.IsOk);
        Assert.Equal("NotConnected|Active|set|set", seenInsideTheTransaction);
        Assert.Equal("NotConnected|NotConnected|null|null", await raw.ScalarAsync<string>(CurrentRowSql, new SqlParameter("@id", connection.ConnectionId)));
        Assert.Single(probe.Commands, command => command.Contains("UPDATE [", StringComparison.Ordinal) && command.Contains("[MetaConnections]", StringComparison.Ordinal));
        Assert.Equal(0, await raw.ScalarAsync<int>(ViolatingRowsSql));
        MetaConnectionView view = Assert.IsType<MetaConnectionView>(await setup.Connections.GetCurrentAsync(CancellationToken.None));
        Assert.False(view.HasUserToken);
        Assert.False(view.HasPageToken);
    }

    [Fact]
    public async Task SetStateAsync_OnlyOnePlatformDisconnected_KeepsBothCiphertextsAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var raw = new PublishingDb(database.ConnectionString);
        NewMetaConnection connection = await SaveWithBothTokensAsync(setup);

        Assert.True((await setup.Connections.SetStateAsync(connection.ConnectionId, PublishingPlatform.Instagram, ConnectionState.NotConnected, s_now, CancellationToken.None)).IsOk);

        Assert.Equal("Active|NotConnected|set|set", await raw.ScalarAsync<string>(CurrentRowSql, new SqlParameter("@id", connection.ConnectionId)));
        Assert.Equal(ConnectionTestData.FakeCiphertext(5).ToArray(), (await setup.Connections.GetTokenCiphertextAsync(connection.ConnectionId, MetaTokenKind.User, CancellationToken.None))!.ToArray());
        Assert.Equal(ConnectionTestData.FakeCiphertext(6).ToArray(), (await setup.Connections.GetTokenCiphertextAsync(connection.ConnectionId, MetaTokenKind.Page, CancellationToken.None))!.ToArray());
    }

    [Fact]
    public async Task Update_BothPlatformsNotConnectedWhileCiphertextRemains_IsRejectedByTheCheckConstraintAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var raw = new PublishingDb(database.ConnectionString);
        NewMetaConnection connection = await SaveWithBothTokensAsync(setup);
        string before = await raw.ScalarAsync<string>(CurrentRowSql, new SqlParameter("@id", connection.ConnectionId));

        SqlException refused = await raw.ExpectErrorAsync(
            CheckConstraintViolation,
            "UPDATE [MetaConnections] SET [FacebookState] = 'NotConnected', [InstagramState] = 'NotConnected' WHERE [Id] = @id",
            new SqlParameter("@id", connection.ConnectionId));

        Assert.Contains(NoCiphertextCheck, refused.Message, StringComparison.Ordinal);
        Assert.Equal(before, await raw.ScalarAsync<string>(CurrentRowSql, new SqlParameter("@id", connection.ConnectionId)));
        Assert.Equal(0, await raw.ScalarAsync<int>(ViolatingRowsSql));
    }

    [Fact]
    public async Task SaveCurrentAsync_ContextsReleasedTogether_LeaveExactlyOneCurrentConnectionAndOnlyItKeepsCiphertextAsync()
    {
        const int contenders = 4;
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var raw = new PublishingDb(database.ConnectionString);
        await setup.Connections.SaveCurrentAsync(ConnectionTestData.Connection(ConnectionTestData.FakeCiphertext(1)), s_now, CancellationToken.None);
        var barrier = new AsyncBarrier(contenders);
        var saved = new List<NewMetaConnection>();
        var races = new List<Task<MetaConnectionView>>();
        for (int index = 0; index < contenders; index++)
        {
            NewMetaConnection next = ConnectionTestData.Connection(ConnectionTestData.FakeCiphertext((byte)(20 + index)));
            saved.Add(next);
            var probe = new CommandProbe();
            probe.RunBefore(CommandProbe.LockRead("MetaConnections"), barrier.SignalAndWaitAsync);
            SqlPublishingStoreHarness contender = database.CreateHarness(probe);
            races.Add(Task.Run(() => contender.Connections.SaveCurrentAsync(next, s_now.AddMinutes(1), CancellationToken.None)));
        }

        await Task.WhenAll(races);

        Assert.Equal(1, await raw.ScalarAsync<int>("SELECT COUNT(*) FROM [MetaConnections] WHERE [IsCurrent] = 1"));
        Assert.Equal(0, await raw.ScalarAsync<int>("SELECT COUNT(*) FROM [MetaConnections] WHERE [IsCurrent] = 0 AND ([UserTokenCiphertext] IS NOT NULL OR [PageTokenCiphertext] IS NOT NULL)"));
        MetaConnectionView current = Assert.IsType<MetaConnectionView>(await setup.Connections.GetCurrentAsync(CancellationToken.None));
        Assert.Contains(saved, connection => connection.ConnectionId == current.ConnectionId);
        Assert.True(current.HasUserToken);
        foreach (NewMetaConnection connection in saved)
        {
            Assert.Equal(1, await raw.ScalarAsync<int>("SELECT COUNT(*) FROM [MetaConnections] WHERE [Id] = @id", new SqlParameter("@id", connection.ConnectionId)));
        }
    }

    private static async Task<NewMetaConnection> SaveWithBothTokensAsync(SqlPublishingStoreHarness setup)
    {
        NewMetaConnection connection = ConnectionTestData.Connection(ConnectionTestData.FakeCiphertext(5)) with { PageToken = ConnectionTestData.FakeCiphertext(6) };
        await setup.Connections.SaveCurrentAsync(connection, s_now, CancellationToken.None);
        return connection;
    }
}
