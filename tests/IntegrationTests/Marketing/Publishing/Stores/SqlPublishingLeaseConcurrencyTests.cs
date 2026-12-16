using Microsoft.Data.SqlClient;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Contracts;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// Concurrent job claims, claim insertion order, lease takeover and the one-time repeat budget against SQL Server. Every
/// contender has its own context, connection and transaction. A barrier holds all contenders just before their first locking read
/// and releases them together, so the database (row locks, conditional updates, unique indexes) decides the winner and no sleep is used.
/// </summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingLeaseConcurrencyTests(PublishingStoreDatabase database)
{
    private const int LeaseWithoutAttempt = 50014;
    private const string RawClaimSql = "UPDATE [PublishJobs] SET [Status] = 'Preparing', [FencingToken] = @token, [CurrentAttemptId] = @attempt, [ClaimedAtUtc] = @at, [LeaseExpiresAtUtc] = @lease WHERE [Id] = @id";
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public async Task TryClaimAsync_ContextsReleasedTogether_ExactlyOneWinsWithItsTokenAndAttemptIntactAndNoOrphanAttemptsAsync(int contenders)
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        var barrier = new AsyncBarrier(contenders);
        var attemptIds = new List<Guid>();
        var races = new List<Task<ClaimResult>>();
        for (int index = 0; index < contenders; index++)
        {
            ClaimRequest request = PublishingTestData.Claim(job.JobId);
            attemptIds.Add(request.NewAttemptId);
            SqlPublishingStoreHarness contender = ContenderAtLockRead(barrier);
            races.Add(Task.Run(() => contender.Jobs.TryClaimAsync(request, CancellationToken.None)));
        }

        ClaimResult[] results = await Task.WhenAll(races);

        ClaimResult winner = Assert.Single(results, result => result.IsClaimed);
        PublishClaim claim = winner.Claim!;
        Assert.All(results.Where(result => !result.IsClaimed), result => Assert.Equal(ClaimOutcome.LeaseHeld, result.Outcome));
        Assert.Equal(1, claim.FencingToken);
        Assert.Equal(1, await new PublishingDb(database.ConnectionString).ScalarAsync<int>("SELECT COUNT(*) FROM [PublishAttempts] WHERE [JobId] = @job", new SqlParameter("@job", job.JobId)));
        PublishAttemptRecord attempt = Assert.Single(await setup.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));
        Assert.Equal(claim.AttemptId, attempt.AttemptId);
        Assert.Equal(1, attempt.AttemptNumber);
        Assert.Equal(1, attempt.FencingToken);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(claim.AttemptId, stored.CurrentAttemptId);
        Assert.Equal(1, stored.FencingToken);
        Assert.Equal(PublishStatus.Preparing, stored.Status);
        foreach (Guid loserAttempt in attemptIds.Where(id => id != claim.AttemptId))
        {
            Assert.Null(await setup.Jobs.GetAttemptAsync(job.JobId, loserAttempt, CancellationToken.None));
        }
    }

    [Fact]
    public async Task TryClaimAsync_RepeatedRoundsOfConcurrentClaims_NeverReuseAnAttemptNumberOrFencingTokenAsync()
    {
        const int rounds = 3;
        const int contenders = 4;
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        DateTimeOffset at = s_now;
        var winners = new List<PublishClaim>();
        for (int round = 0; round < rounds; round++)
        {
            var barrier = new AsyncBarrier(contenders);
            DateTimeOffset claimAt = at;
            ClaimResult[] results = await Task.WhenAll(
                Enumerable.Range(0, contenders).Select(_ =>
                {
                    SqlPublishingStoreHarness contender = ContenderAtLockRead(barrier);
                    return Task.Run(() => contender.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId, nowUtc: claimAt), CancellationToken.None));
                }));
            PublishClaim winner = Assert.Single(results, result => result.IsClaimed).Claim!;
            winners.Add(winner);
            at = claimAt.AddMinutes(11);
            Assert.True((await StoreFlows.TakeOverAsync(setup.Jobs, winner, at)).IsTakenOver);
            at = at.AddMinutes(1);
        }

        IReadOnlyList<PublishAttemptRecord> history = await setup.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None);
        Assert.Equal([1, 2, 3], history.Select(attempt => attempt.AttemptNumber));
        Assert.Equal(rounds, history.Select(attempt => attempt.FencingToken).Distinct().Count());
        Assert.Equal(rounds, history.Select(attempt => attempt.AttemptId).Distinct().Count());
        Assert.Equal(winners.Select(winner => winner.AttemptId), history.Select(attempt => attempt.AttemptId));
        Assert.Equal(winners.Select(winner => winner.FencingToken), history.Select(attempt => attempt.FencingToken));
        Assert.Equal(rounds, await new PublishingDb(database.ConnectionString).ScalarAsync<int>("SELECT COUNT(*) FROM [PublishAttempts] WHERE [JobId] = @job", new SqlParameter("@job", job.JobId)));
    }

    [Fact]
    public async Task TryClaimAsync_AttemptRowIsWrittenBeforeTheJobNamesIt_AndTheOppositeOrderIsRefusedByTheDatabaseAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var raw = new PublishingDb(database.ConnectionString);
        (_, PublishJobRecord first) = await PublishingTestData.CreateJobAsync(setup);

        // Job first, attempt second: the lease trigger (50014) refuses the job update because the attempt does not exist yet.
        await using (SqlConnection connection = await raw.OpenAsync())
        await using (SqlTransaction transaction = connection.BeginTransaction())
        {
            SqlException refused = await Assert.ThrowsAsync<SqlException>(() => PublishingDb.ExecuteAsync(connection, transaction, RawClaimSql, ClaimParameters(first.JobId, Guid.NewGuid())));
            Assert.Contains(refused.Errors.Cast<SqlError>(), error => error.Number == LeaseWithoutAttempt);
        }

        Assert.Equal(first, await setup.Jobs.GetJobAsync(first.JobId, CancellationToken.None));
        Assert.Empty(await setup.Jobs.GetAttemptHistoryAsync(first.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));

        // Attempt first, job second, in one transaction: accepted. This is the order the store uses.
        (_, PublishJobRecord second) = await PublishingTestData.CreateJobAsync(setup);
        Guid attemptId = Guid.NewGuid();
        await using (SqlConnection connection = await raw.OpenAsync())
        await using (SqlTransaction transaction = connection.BeginTransaction())
        {
            await PublishingDb.InsertAsync(connection, transaction, "PublishAttempts", PublishingDb.AttemptRow(second.JobId, attemptId, 1, 1, PublishingTestData.InstagramDestination));
            await PublishingDb.ExecuteAsync(connection, transaction, RawClaimSql, ClaimParameters(second.JobId, attemptId));
            await transaction.CommitAsync();
        }

        Assert.Equal(attemptId, (await setup.Jobs.GetJobAsync(second.JobId, CancellationToken.None))!.CurrentAttemptId);

        // The store itself commits the claim (attempt, then job) on a third job.
        (_, PublishJobRecord third) = await PublishingTestData.CreateJobAsync(setup);
        PublishClaim claim = await PublishingTestData.ClaimAsync(setup, third.JobId);
        Assert.Equal(claim.AttemptId, (await setup.Jobs.GetJobAsync(third.JobId, CancellationToken.None))!.CurrentAttemptId);
        Assert.Equal(claim.AttemptId, Assert.Single(await setup.Jobs.GetAttemptHistoryAsync(third.JobId, PublishingTestData.InstagramDestination, CancellationToken.None)).AttemptId);
    }

    [Theory]
    [InlineData("token")]
    [InlineData("attempt")]
    public async Task TryTakeOverExpiredLeaseAsync_StaleFencingTokenOrAttemptId_IsRefusedAndChangesNothingAsync(string stale)
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(setup, job.JobId);
        PublishJobRecord current = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        var keys = new SnapshotKeys(request.ApprovalId, job.JobId, request.Snapshot.Content.PreparedImage.Id);
        string before = await StoreSnapshot.TakeAsync(database.ConnectionString, keys);
        var takeover = new TakeoverRequest(
            job.JobId,
            stale == "token" ? current.FencingToken + 1 : current.FencingToken,
            stale == "attempt" ? Guid.NewGuid() : claim.AttemptId,
            current.Version,
            PublishEvent.LeaseExpiredOutcomeUnknown,
            s_now.AddMinutes(11));

        TakeoverResult result = await setup.Jobs.TryTakeOverExpiredLeaseAsync(takeover, CancellationToken.None);

        Assert.Equal(TakeoverOutcome.StaleRead, result.Outcome);
        Assert.Equal(before, await StoreSnapshot.TakeAsync(database.ConnectionString, keys));
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_ContextsReleasedTogetherFromTheSameRead_ExactlyOneWinsAndTheAttemptIsSettledOnceAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(setup, job.JobId);
        PublishJobRecord current = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        var request = new TakeoverRequest(job.JobId, current.FencingToken, claim.AttemptId, current.Version, PublishEvent.LeaseExpiredOutcomeUnknown, s_now.AddMinutes(11));
        var barrier = new AsyncBarrier(4);

        TakeoverResult[] results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ =>
            {
                SqlPublishingStoreHarness contender = ContenderAtLockRead(barrier);
                return Task.Run(() => contender.Jobs.TryTakeOverExpiredLeaseAsync(request, CancellationToken.None));
            }));

        Assert.Single(results, result => result.IsTakenOver);
        Assert.All(results.Where(result => !result.IsTakenOver), result => Assert.Equal(TakeoverOutcome.StaleRead, result.Outcome));
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, stored.Status);
        Assert.Equal(current.FencingToken + 1, stored.FencingToken);
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await setup.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.OutcomeUnknown, attempt.Outcome);
        Assert.Single(await setup.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_StartedCallWithNoOutcome_NeverAllowsAReRunAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(setup, job.JobId);
        PublishJobRecord current = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        var reRun = new TakeoverRequest(job.JobId, current.FencingToken, claim.AttemptId, current.Version, PublishEvent.LeaseExpiredReRunSafe, s_now.AddMinutes(11));

        TakeoverResult refused = await setup.Jobs.TryTakeOverExpiredLeaseAsync(reRun, CancellationToken.None);
        TakeoverResult unknown = await StoreFlows.TakeOverAsync(setup.Jobs, claim, s_now.AddMinutes(11));
        ClaimResult claimAfter = await setup.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId, nowUtc: s_now.AddMinutes(12)), CancellationToken.None);

        Assert.False(refused.IsTakenOver);
        Assert.True(unknown.IsTakenOver);
        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, unknown.JobStatus);
        Assert.False(claimAfter.IsClaimed);
        Assert.Equal(ClaimOutcome.IllegalTransition, claimAfter.Outcome);
        Assert.Single(await setup.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));
    }

    [Fact]
    public async Task RecordReconciledNoMatchAsync_TwoContextsWithTheSameClaimReleasedTogether_ExactlyOneConsumesTheRepeatBudgetAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
        PublishClaim reconcile = await PublishingTestData.ReconciliationClaimAsync(setup, job.JobId, s_now.AddHours(1));
        var barrier = new AsyncBarrier(2);

        StoreWriteResult[] results = await Task.WhenAll(
            Enumerable.Range(0, 2).Select(_ =>
            {
                SqlPublishingStoreHarness contender = ContenderAtLockRead(barrier);
                return Task.Run(() => contender.Jobs.RecordReconciledNoMatchAsync(reconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None));
            }));

        Assert.Single(results, result => result.IsOk);
        // The loser finds the winner's release: its claim is over, so it is LeaseLost (not a second budget decision).
        Assert.Single(results, result => result.Status == StoreWriteStatus.LeaseLost);
        IReadOnlyList<PublishAttemptRecord> history = await setup.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None);
        Assert.Equal(1, history.Count(attempt => attempt.Outcome == AttemptOutcome.ReconciledNoMatch));
        Assert.Equal(PublishStatus.Scheduled, (await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task RecordReconciledNoMatchAsync_BudgetAlreadySpentAndTwoConcurrentReconcilers_BothAreRefusedAndTheJobStaysUnknownAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
        PublishClaim firstReconcile = await PublishingTestData.ReconciliationClaimAsync(setup, job.JobId, s_now.AddHours(1));
        Assert.True((await setup.Jobs.RecordReconciledNoMatchAsync(firstReconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None)).IsOk);
        PublishClaim second = await PublishingTestData.StartPublishingAsync(setup, job.JobId, nowUtc: s_now.AddHours(2));
        await PublishingTestData.RecordUncertainAsync(setup, second, s_now.AddHours(2));
        PublishClaim secondReconcile = await PublishingTestData.ReconciliationClaimAsync(setup, job.JobId, s_now.AddHours(3));
        var keys = new SnapshotKeys(request.ApprovalId, job.JobId, request.Snapshot.Content.PreparedImage.Id);
        string before = await StoreSnapshot.TakeAsync(database.ConnectionString, keys);
        var barrier = new AsyncBarrier(2);

        StoreWriteResult[] results = await Task.WhenAll(
            Enumerable.Range(0, 2).Select(_ =>
            {
                SqlPublishingStoreHarness contender = ContenderAtLockRead(barrier);
                return Task.Run(() => contender.Jobs.RecordReconciledNoMatchAsync(secondReconcile, new ReconciledNoMatchWrite(s_now.AddHours(3)), CancellationToken.None));
            }));

        Assert.All(results, result => Assert.Equal(StoreWriteStatus.RepeatBudgetSpent, result.Status));
        Assert.Equal(before, await StoreSnapshot.TakeAsync(database.ConnectionString, keys));
        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, (await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    private static SqlParameter[] ClaimParameters(Guid jobId, Guid attemptId) =>
    [
        new SqlParameter("@token", 1L),
        new SqlParameter("@attempt", attemptId),
        new SqlParameter("@at", PublishingDb.Now),
        new SqlParameter("@lease", PublishingDb.Now.AddMinutes(5)),
        new SqlParameter("@id", jobId),
    ];

    /// <summary>A harness whose first locking read of a job waits at the barrier, so all contenders issue it together.</summary>
    private SqlPublishingStoreHarness ContenderAtLockRead(AsyncBarrier barrier)
    {
        var probe = new CommandProbe();
        probe.RunBefore(CommandProbe.LockRead("PublishJobs"), barrier.SignalAndWaitAsync);
        return database.CreateHarness(probe);
    }
}
