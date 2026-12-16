using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using PenguinPlank.Infrastructure.Marketing.Publishing;
using PenguinPlank.Infrastructure.Persistence;
using UnitTests.Marketing.Publishing.Fakes;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// A barrier built on a <see cref="TaskCompletionSource"/>: every participant signals and waits, and all are released when the
/// last one arrives. It replaces sleeps in the concurrency tests, so the participants are poised at the same statement before
/// any of them runs it. The wait has a generous ceiling only so a defect fails the test instead of hanging the run.
/// </summary>
internal sealed class AsyncBarrier
{
    private static readonly TimeSpan s_ceiling = TimeSpan.FromSeconds(60);

    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _remaining;

    public AsyncBarrier(int participants)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(participants, 1);
        _remaining = participants;
    }

    public Task SignalAndWaitAsync()
    {
        if (Interlocked.Decrement(ref _remaining) == 0)
        {
            _released.TrySetResult();
        }

        return _released.Task.WaitAsync(s_ceiling);
    }
}

/// <summary>
/// Proves that an operation is waiting on a lock, by reading <c>sys.dm_exec_requests</c> from an independent connection to the isolated
/// database: a request whose text contains a fragment, whose wait is a lock wait and whose <c>blocking_session_id</c> is another session.
/// The store test classes of one collection run one at a time, so every blocked request in the isolated database belongs to the running test.
/// </summary>
internal static class SqlBlocking
{
    private const string CountSql = """
        SELECT COUNT(*) FROM sys.dm_exec_requests AS request
        CROSS APPLY sys.dm_exec_sql_text(request.sql_handle) AS statement
        WHERE request.database_id = DB_ID() AND request.session_id <> @@SPID AND request.blocking_session_id > 0
          AND request.wait_type LIKE N'LCK%' AND statement.text LIKE @fragment
        """;

    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Waits until at least <paramref name="expected"/> requests that mention <paramref name="sqlFragment"/> are blocked on a lock. Fails
    /// the test when <paramref name="operation"/> completes first (it did not wait) and gives up after a generous bound so a defect cannot hang the run.
    /// </summary>
    /// <param name="connectionString">The isolated database.</param>
    /// <param name="operation">The operation expected to wait.</param>
    /// <param name="sqlFragment">A fragment of the blocked statement, for example a table name.</param>
    /// <param name="expected">How many blocked requests to wait for.</param>
    /// <returns>A task that completes once the blocking is observed.</returns>
    public static async Task WaitUntilBlockedAsync(string connectionString, Task operation, string sqlFragment, int expected = 1)
    {
        using var limit = new CancellationTokenSource(s_limit);
        await using var observer = new SqlConnection(connectionString);
        await observer.OpenAsync(limit.Token);
        while (true)
        {
            Assert.False(operation.IsCompleted, "The operation finished before it was seen waiting on a lock, so it did not wait.");
            await using var command = new SqlCommand(CountSql, observer);
            command.Parameters.AddWithValue("@fragment", $"%{sqlFragment}%");
            if (Convert.ToInt32(await command.ExecuteScalarAsync(limit.Token), System.Globalization.CultureInfo.InvariantCulture) >= expected)
            {
                return;
            }

            await Task.Yield();
        }
    }
}

/// <summary>
/// A row lock (<c>UPDLOCK, ROWLOCK</c>) held by a raw transaction on its own connection, so a test can queue store operations behind a
/// known lock before releasing it. Disposing releases the lock (rolls the transaction back, changing nothing).
/// </summary>
internal sealed class HeldRowLock : IAsyncDisposable
{
    private readonly SqlConnection _connection;
    private SqlTransaction? _transaction;

    private HeldRowLock(SqlConnection connection, SqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    /// <summary>Takes the lock on the row with the given id and keeps it until <see cref="ReleaseAsync"/> or disposal.</summary>
    /// <param name="connectionString">The isolated database.</param>
    /// <param name="table">The table name (a trusted constant of the test).</param>
    /// <param name="id">The row id.</param>
    /// <returns>The held lock.</returns>
    public static async Task<HeldRowLock> AcquireAsync(string connectionString, string table, Guid id)
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        SqlTransaction transaction = connection.BeginTransaction();
        await using var command = new SqlCommand($"SELECT COUNT(*) FROM [{table}] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = @id", connection, transaction);
        command.Parameters.AddWithValue("@id", id);
        Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture));
        return new HeldRowLock(connection, transaction);
    }

    /// <summary>Releases the lock.</summary>
    /// <returns>A task that completes when the lock is released.</returns>
    public async Task ReleaseAsync()
    {
        SqlTransaction? transaction = Interlocked.Exchange(ref _transaction, null);
        if (transaction is not null)
        {
            await transaction.RollbackAsync();
            await transaction.DisposeAsync();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await ReleaseAsync();
        await _connection.DisposeAsync();
    }
}

/// <summary>The stores a rollback or race test drives through one fault-injecting or hook-carrying probe, each on its own contexts.</summary>
internal sealed class StoreSet
{
    public StoreSet(IDbContextFactory<PenguinPlankDbContext> factory)
    {
        Approvals = new EfPublishingApprovalStore(factory);
        Jobs = new EfPublishJobStore(factory, TimeProvider.System);
        Purge = new EfPreparedImagePurgeStore(factory);
        Connections = new EfMetaConnectionStore(factory);
        Links = new EfDeliveryLinkStore(factory);
    }

    public EfPublishingApprovalStore Approvals { get; }

    public EfPublishJobStore Jobs { get; }

    public EfPreparedImagePurgeStore Purge { get; }

    public EfMetaConnectionStore Connections { get; }

    public EfDeliveryLinkStore Links { get; }
}

/// <summary>The keys of the rows whose state a test compares before and after an operation. Unused keys stay empty.</summary>
/// <param name="ApprovalId">The approval.</param>
/// <param name="JobId">The job.</param>
/// <param name="ImageId">The prepared image.</param>
/// <param name="FirstConnectionId">A Meta connection.</param>
/// <param name="SecondConnectionId">Another Meta connection.</param>
internal sealed record SnapshotKeys(Guid ApprovalId, Guid JobId, Guid ImageId, Guid FirstConnectionId = default, Guid SecondConnectionId = default);

/// <summary>Reads the complete state of the rows an operation may touch as one string, so "nothing changed" is a string comparison that includes every column and the row versions.</summary>
internal static class StoreSnapshot
{
    private const string Sql = """
        SELECT CONCAT(
          (SELECT * FROM [PublishApprovals] WHERE [Id] = @approval ORDER BY [Id] FOR JSON PATH, INCLUDE_NULL_VALUES), '|',
          (SELECT * FROM [PublishJobs] WHERE [Id] = @job ORDER BY [Id] FOR JSON PATH, INCLUDE_NULL_VALUES), '|',
          (SELECT * FROM [PublishAttempts] WHERE [JobId] = @job ORDER BY [AttemptNumber] FOR JSON PATH, INCLUDE_NULL_VALUES), '|',
          (SELECT * FROM [PublishEvidence] WHERE [ApprovalId] = @approval ORDER BY [Id] FOR JSON PATH, INCLUDE_NULL_VALUES), '|',
          (SELECT * FROM [PublishAuditEntries] WHERE [JobId] = @job OR [ApprovalId] = @approval ORDER BY [Id] FOR JSON PATH, INCLUDE_NULL_VALUES), '|',
          (SELECT * FROM [PreparedImages] WHERE [Id] = @image ORDER BY [Id] FOR JSON PATH, INCLUDE_NULL_VALUES), '|',
          (SELECT * FROM [DeliveryLinks] WHERE [PreparedImageId] = @image ORDER BY [Id] FOR JSON PATH, INCLUDE_NULL_VALUES), '|',
          (SELECT * FROM [MetaConnections] WHERE [Id] IN (@first, @second) ORDER BY [Id] FOR JSON PATH, INCLUDE_NULL_VALUES))
        """;

    public static Task<string> TakeAsync(string connectionString, SnapshotKeys keys) =>
        new PublishingDb(connectionString).ScalarAsync<string>(
            Sql,
            new SqlParameter("@approval", keys.ApprovalId),
            new SqlParameter("@job", keys.JobId),
            new SqlParameter("@image", keys.ImageId),
            new SqlParameter("@first", keys.FirstConnectionId),
            new SqlParameter("@second", keys.SecondConnectionId));
}

/// <summary>Multi-step flows shared by the store tests.</summary>
internal static class StoreFlows
{
    /// <summary>Takes the takeover decision from the stored attempt, as the worker does, and applies it.</summary>
    /// <param name="jobs">The job store.</param>
    /// <param name="claim">The claim whose lease expired.</param>
    /// <param name="nowUtc">The time of the takeover.</param>
    /// <returns>The result of the takeover.</returns>
    public static async Task<TakeoverResult> TakeOverAsync(IPublishJobStore jobs, PublishClaim claim, DateTimeOffset nowUtc)
    {
        PublishJobRecord current = Assert.IsType<PublishJobRecord>(await jobs.GetJobAsync(claim.JobId, CancellationToken.None));
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await jobs.GetAttemptAsync(claim.JobId, claim.AttemptId, CancellationToken.None));
        PublishEvent takeoverEvent = AttemptTakeoverPolicy.ToEvent(AttemptTakeoverPolicy.Decide(attempt, current.LeaseExpiresAtUtc!.Value, nowUtc))!.Value;
        return await jobs.TryTakeOverExpiredLeaseAsync(new TakeoverRequest(claim.JobId, current.FencingToken, claim.AttemptId, current.Version, takeoverEvent, nowUtc), CancellationToken.None);
    }
}

/// <summary>Assertions shared by the store tests.</summary>
internal static class StoreAssert
{
    /// <summary>Asserts that the action throws and that the injected failure is in the exception chain (EF wraps what a command throws).</summary>
    /// <param name="action">The action.</param>
    /// <returns>A task that completes when the assertion is done.</returns>
    public static async Task ThrowsInjectedAsync(Func<Task> action)
    {
        Exception thrown = await Assert.ThrowsAnyAsync<Exception>(action);
        Assert.True(IsInjected(thrown), $"The exception was not the injected failure: {thrown}");
    }

    /// <summary>Returns whether the injected failure (a probe failure or a SQL <c>THROW</c> of the given number) is in the exception chain.</summary>
    /// <param name="exception">The exception.</param>
    /// <param name="sqlNumber">The SQL error number a test trigger raises, or 0 to look only for the probe failure.</param>
    /// <returns>True when found.</returns>
    public static bool IsInjected(Exception exception, int sqlNumber = 0)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is InjectedFailureException || (sqlNumber != 0 && current is SqlException sql && sql.Errors.Cast<SqlError>().Any(error => error.Number == sqlNumber)))
            {
                return true;
            }
        }

        return false;
    }
}
