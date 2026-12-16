using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>An in-memory <see cref="IMetaConnectionStore"/>. Views never contain ciphertext; the ciphertext read method does.</summary>
internal sealed class InMemoryMetaConnectionStore : IMetaConnectionStore
{
    private readonly InMemoryPublishingDatabase _database;

    public InMemoryMetaConnectionStore(InMemoryPublishingDatabase database)
    {
        _database = database;
    }

    /// <inheritdoc />
    public Task<MetaConnectionView?> GetCurrentAsync(CancellationToken cancellationToken) =>
        _database.ReadAsync(
            () => _database.Connections.Values.FirstOrDefault(connection => connection.IsCurrent) is { } current ? ToView(current) : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<MetaConnectionView> SaveCurrentAsync(NewMetaConnection connection, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _database.TransactAsync(
            () =>
            {
                foreach (StoredMetaConnection previous in _database.Connections.Values.Where(existing => existing.IsCurrent).ToList())
                {
                    _database.Faults.Step("connection.retirePrevious");
                    _database.Connections[previous.Source.ConnectionId] = previous with
                    {
                        IsCurrent = false,
                        HasUserToken = false,
                        HasPageToken = false,
                        Source = previous.Source with { UserToken = null, PageToken = null },
                        Version = _database.NextVersion(),
                    };
                }

                var stored = new StoredMetaConnection(
                    connection,
                    true,
                    null,
                    OwnerConfirmations.None,
                    connection.FacebookState,
                    connection.InstagramState,
                    connection.UserToken is not null,
                    connection.PageToken is not null,
                    _database.NextVersion());
                _database.Faults.Step("connection.insert");
                _database.Connections[connection.ConnectionId] = stored;
                return ToView(stored);
            },
            _ => true,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> SetStateAsync(Guid connectionId, PublishingPlatform platform, ConnectionState state, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        Update(
            connectionId,
            stored =>
            {
                StoredMetaConnection changed = platform == PublishingPlatform.Facebook ? stored with { FacebookState = state } : stored with { InstagramState = state };

                // The relational check refuses a ciphertext on a connection whose two platforms are both NotConnected,
                // so the same write clears it (CK_MetaConnections_NotConnectedHasNoCiphertext).
                bool bothDisconnected = changed.FacebookState == ConnectionState.NotConnected && changed.InstagramState == ConnectionState.NotConnected;
                return bothDisconnected
                    ? changed with { HasUserToken = false, HasPageToken = false, Source = changed.Source with { UserToken = null, PageToken = null } }
                    : changed;
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordTokenInvalidatedAsync(Guid connectionId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        Update(connectionId, stored => stored with { TokenInvalidatedAtUtc = nowUtc }, cancellationToken);

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordConfirmationsAsync(Guid connectionId, OwnerConfirmations confirmations, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(confirmations);
        return Update(connectionId, stored => stored with { Confirmations = confirmations }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ProtectedToken?> GetTokenCiphertextAsync(Guid connectionId, MetaTokenKind kind, CancellationToken cancellationToken) =>
        _database.ReadAsync(
            () => _database.Connections.TryGetValue(connectionId, out StoredMetaConnection? stored)
                ? (kind == MetaTokenKind.User ? stored.Source.UserToken : stored.Source.PageToken)
                : null,
            cancellationToken);

    /// <inheritdoc />
    public Task<StoreWriteResult> ClearTokensAsync(Guid connectionId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        Update(
            connectionId,
            stored => stored with
            {
                HasUserToken = false,
                HasPageToken = false,
                Source = stored.Source with { UserToken = null, PageToken = null },
            },
            cancellationToken);

    private Task<StoreWriteResult> Update(Guid connectionId, Func<StoredMetaConnection, StoredMetaConnection> change, CancellationToken cancellationToken) =>
        _database.TransactAsync(
            () =>
            {
                if (!_database.Connections.TryGetValue(connectionId, out StoredMetaConnection? stored) || !stored.IsCurrent)
                {
                    return StoreWriteResult.NotFound("The connection does not exist or is not current.");
                }

                _database.Faults.Step("connection.update");
                _database.Connections[connectionId] = change(stored) with { Version = _database.NextVersion() };
                return StoreWriteResult.Ok();
            },
            result => result.IsOk,
            cancellationToken);

    private static MetaConnectionView ToView(StoredMetaConnection stored) =>
        new(
            stored.Source.ConnectionId,
            stored.Source.Route,
            stored.FacebookState,
            stored.InstagramState,
            [.. stored.Source.GrantedScopes],
            stored.Source.TokenType,
            stored.Source.IssuedAtUtc,
            stored.Source.ExpiresAtUtc,
            stored.Source.DataAccessExpiresAtUtc,
            stored.TokenInvalidatedAtUtc,
            stored.Source.TokenLastFour,
            stored.HasUserToken,
            stored.HasPageToken,
            stored.Source.PageId,
            stored.Source.InstagramAccountId,
            MetaInstagramAccountType.Unknown,
            MetaVisibilityStatus.Unknown,
            stored.Confirmations,
            stored.Version);
}
