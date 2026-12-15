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
