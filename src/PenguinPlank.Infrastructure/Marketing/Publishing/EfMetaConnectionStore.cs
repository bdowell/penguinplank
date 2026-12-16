using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing.Publishing;

/// <summary>
/// The SQL Server implementation of <see cref="IMetaConnectionStore"/>. It stores and returns only the opaque ciphertext
/// (<see cref="ProtectedToken"/>); the vault encrypts and decrypts, and no view carries a ciphertext. Saving a connection demotes
/// the previous current row and clears its ciphertext in ONE update before the new row is inserted (the filtered unique index
/// allows one current row). The same <c>UPDATE</c> that sets both platform states to <c>NotConnected</c> clears both
/// ciphertext columns, because <c>CK_MetaConnections_NotConnectedHasNoCiphertext</c> refuses that combination otherwise.
/// </summary>
public sealed class EfMetaConnectionStore : IMetaConnectionStore
{
    private const char ScopeSeparator = ',';

    private readonly IDbContextFactory<PenguinPlankDbContext> _factory;

    /// <summary>Initializes the store.</summary>
    /// <param name="factory">Creates one context per operation.</param>
    public EfMetaConnectionStore(IDbContextFactory<PenguinPlankDbContext> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    /// <inheritdoc />
    public async Task<MetaConnectionView?> GetCurrentAsync(CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        StoredMetaConnection? row = await db.Set<StoredMetaConnection>().AsNoTracking().SingleOrDefaultAsync(item => item.IsCurrent, cancellationToken).ConfigureAwait(false);
        return row is null ? null : ToView(row);
    }

    /// <inheritdoc />
    public Task<MetaConnectionView> SaveCurrentAsync(NewMetaConnection connection, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return PublishingStoreSupport.RunAsync(_factory, (db, token) => SaveAsync(db, connection, nowUtc, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> SetStateAsync(Guid connectionId, PublishingPlatform platform, ConnectionState state, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        PublishingStoreSupport.RunAsync(
            _factory,
            async (db, token) =>
            {
                StoredMetaConnection? row = await LockCurrentAsync(db, connectionId, token).ConfigureAwait(false);
                if (row is null)
                {
                    return TransactionOutcome<StoreWriteResult>.RolledBack(NotCurrent());
                }

                ConnectionState facebook = platform == PublishingPlatform.Facebook ? state : row.FacebookState;
                ConnectionState instagram = platform == PublishingPlatform.Instagram ? state : row.InstagramState;
                bool bothDisconnected = facebook == ConnectionState.NotConnected && instagram == ConnectionState.NotConnected;
                int rows = await db.Set<StoredMetaConnection>()
                    .Where(item => item.Id == connectionId && item.IsCurrent)
                    .ExecuteUpdateAsync(
                        setters =>
                        {
                            setters
                                .SetProperty(item => item.FacebookState, facebook)
                                .SetProperty(item => item.InstagramState, instagram)
                                .SetProperty(item => item.UpdatedAtUtc, nowUtc);
                            if (bothDisconnected)
                            {
                                setters
                                    .SetProperty(item => item.UserTokenCiphertext, (byte[]?)null)
                                    .SetProperty(item => item.PageTokenCiphertext, (byte[]?)null);
                            }
                        },
                        token)
                    .ConfigureAwait(false);
                return Outcome(rows);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordTokenInvalidatedAsync(Guid connectionId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        UpdateCurrentAsync(
            connectionId,
            setters => setters.SetProperty(item => item.TokenInvalidatedAtUtc, (DateTimeOffset?)nowUtc).SetProperty(item => item.UpdatedAtUtc, nowUtc),
            cancellationToken);

    /// <inheritdoc />
    public Task<StoreWriteResult> RecordConfirmationsAsync(Guid connectionId, OwnerConfirmations confirmations, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(confirmations);
        return UpdateCurrentAsync(
            connectionId,
            setters => setters
                .SetProperty(item => item.InstagramAccountTypeConfirmedAtUtc, confirmations.InstagramAccountTypeConfirmedAtUtc)
                .SetProperty(item => item.PagePublishingAuthorizationConfirmedAtUtc, confirmations.PageAuthorizationConfirmedAtUtc)
                .SetProperty(item => item.PageTwoFactorConfirmedAtUtc, confirmations.TwoFactorConfirmedAtUtc)
                .SetProperty(item => item.UpdatedAtUtc, nowUtc),
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ProtectedToken?> GetTokenCiphertextAsync(Guid connectionId, MetaTokenKind kind, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = await _factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        byte[]? bytes = kind == MetaTokenKind.User
            ? await db.Set<StoredMetaConnection>().AsNoTracking().Where(item => item.Id == connectionId).Select(item => item.UserTokenCiphertext).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            : await db.Set<StoredMetaConnection>().AsNoTracking().Where(item => item.Id == connectionId).Select(item => item.PageTokenCiphertext).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return bytes is null ? null : new ProtectedToken(bytes);
    }

    /// <inheritdoc />
    public Task<StoreWriteResult> ClearTokensAsync(Guid connectionId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        UpdateCurrentAsync(
            connectionId,
            setters => setters
                .SetProperty(item => item.UserTokenCiphertext, (byte[]?)null)
                .SetProperty(item => item.PageTokenCiphertext, (byte[]?)null)
                .SetProperty(item => item.UpdatedAtUtc, nowUtc),
            cancellationToken);

    private static async Task<TransactionOutcome<MetaConnectionView>> SaveAsync(PenguinPlankDbContext db, NewMetaConnection connection, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        // A key-range lock on the current row, so two concurrent saves run one after the other.
        await db.Database
            .SqlQuery<Guid>($"SELECT [Id] AS [Value] FROM [MetaConnections] WITH (UPDLOCK, HOLDLOCK) WHERE [IsCurrent] = 1")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        await db.Set<StoredMetaConnection>()
            .Where(item => item.IsCurrent)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(item => item.IsCurrent, false)
                    .SetProperty(item => item.UserTokenCiphertext, (byte[]?)null)
                    .SetProperty(item => item.PageTokenCiphertext, (byte[]?)null)
                    .SetProperty(item => item.UpdatedAtUtc, nowUtc),
                cancellationToken)
            .ConfigureAwait(false);
        var row = new StoredMetaConnection
        {
            Id = connection.ConnectionId,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            Route = connection.Route,
            IsCurrent = true,
            FacebookState = connection.FacebookState,
            InstagramState = connection.InstagramState,
            GrantedScopes = string.Join(ScopeSeparator, connection.GrantedScopes),
            TokenType = connection.TokenType,
            IssuedAtUtc = connection.IssuedAtUtc,
            ExpiresAtUtc = connection.ExpiresAtUtc,
            DataAccessExpiresAtUtc = connection.DataAccessExpiresAtUtc,
            TokenLastFour = connection.TokenLastFour,
            UserTokenCiphertext = connection.UserToken?.ToArray(),
            PageTokenCiphertext = connection.PageToken?.ToArray(),
            PageId = connection.PageId,
            InstagramAccountId = connection.InstagramAccountId,
            InstagramAccountType = MetaInstagramAccountType.Unknown,
            VisibilityStatus = MetaVisibilityStatus.Unknown,
        };
        db.Add(row);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        StoredMetaConnection saved = await db.Set<StoredMetaConnection>().AsNoTracking().SingleAsync(item => item.Id == connection.ConnectionId, cancellationToken).ConfigureAwait(false);
        return TransactionOutcome<MetaConnectionView>.Committed(ToView(saved));
    }

    private Task<StoreWriteResult> UpdateCurrentAsync(
        Guid connectionId,
        Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<StoredMetaConnection>> change,
        CancellationToken cancellationToken) =>
        PublishingStoreSupport.RunAsync(
            _factory,
            async (db, token) =>
            {
                StoredMetaConnection? row = await LockCurrentAsync(db, connectionId, token).ConfigureAwait(false);
                if (row is null)
                {
                    return TransactionOutcome<StoreWriteResult>.RolledBack(NotCurrent());
                }

                int rows = await db.Set<StoredMetaConnection>()
                    .Where(item => item.Id == connectionId && item.IsCurrent)
                    .ExecuteUpdateAsync(change, token)
                    .ConfigureAwait(false);
                return Outcome(rows);
            },
            cancellationToken);

    private static Task<StoredMetaConnection?> LockCurrentAsync(PenguinPlankDbContext db, Guid connectionId, CancellationToken cancellationToken) =>
        db.Set<StoredMetaConnection>()
            .FromSql($"SELECT * FROM [MetaConnections] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {connectionId} AND [IsCurrent] = 1")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

    private static StoreWriteResult NotCurrent() => StoreWriteResult.NotFound("The connection does not exist or is not current.");

    private static TransactionOutcome<StoreWriteResult> Outcome(int rows) =>
        rows == 1
            ? TransactionOutcome<StoreWriteResult>.Committed(StoreWriteResult.Ok())
            : TransactionOutcome<StoreWriteResult>.RolledBack(NotCurrent());

    private static MetaConnectionView ToView(StoredMetaConnection row) =>
        new(
            row.Id,
            row.Route,
            row.FacebookState,
            row.InstagramState,
            row.GrantedScopes.Length == 0 ? [] : [.. row.GrantedScopes.Split(ScopeSeparator)],
            row.TokenType,
            row.IssuedAtUtc,
            row.ExpiresAtUtc,
            row.DataAccessExpiresAtUtc,
            row.TokenInvalidatedAtUtc,
            row.TokenLastFour,
            row.UserTokenCiphertext is not null,
            row.PageTokenCiphertext is not null,
            row.PageId,
            row.InstagramAccountId,
            row.InstagramAccountType,
            row.VisibilityStatus,
            new OwnerConfirmations(row.InstagramAccountTypeConfirmedAtUtc, row.PagePublishingAuthorizationConfirmedAtUtc, row.PageTwoFactorConfirmedAtUtc),
            PublishingStoreSupport.ToVersion(row.RowVersion));
}
