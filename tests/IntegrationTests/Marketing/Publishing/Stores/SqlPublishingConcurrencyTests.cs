using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Contracts;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// Concurrency and restart behaviour of the SQL Server job store with independent connections: every concurrent caller has its own
/// context, connection and transaction (the store creates one per operation), so the database, not a shared object, decides who wins.
/// </summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingConcurrencyTests(PublishingStoreDatabase database)
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    [Fact]
    public async Task TryClaimAsync_SixteenIndependentConnectionsQueuedOnTheJobRowLock_ExactlyOneWinsAndLeavesExactlyOneAttemptAsync()
    {
        SqlPublishingStoreHarness harness = database.CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await using HeldRowLock held = await HeldRowLock.AcquireAsync(database.ConnectionString, "PublishJobs", job.JobId);

        Task<ClaimResult>[] claims = [.. Enumerable.Range(0, 16).Select(_ => Task.Run(() => harness.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId), CancellationToken.None)))];
        await SqlBlocking.WaitUntilBlockedAsync(database.ConnectionString, Task.WhenAny(claims), "PublishJobs", expected: 16);
        await held.ReleaseAsync();
        ClaimResult[] results = await Task.WhenAll(claims);

        ClaimResult winner = Assert.Single(results, result => result.IsClaimed);
        Assert.All(results.Where(result => !result.IsClaimed), result => Assert.Equal(ClaimOutcome.LeaseHeld, result.Outcome));
        Assert.Equal(1, winner.Claim!.FencingToken);
        PublishAttemptRecord attempt = Assert.Single(await harness.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));
        Assert.Equal(winner.Claim.AttemptId, attempt.AttemptId);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(winner.Claim.AttemptId, stored.CurrentAttemptId);
        Assert.Equal(1, stored.FencingToken);
    }

    [Fact]
    public async Task TryClaimAsync_ConflictingAttemptInsertedBetweenTheReadAndTheInsert_IsATypedLossWithNoOrphanAttemptAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        var probe = new CommandProbe();
        SqlPublishingStoreHarness racing = database.CreateHarness(probe);
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        var db = new PublishingDb(database.ConnectionString);
        Guid rival = Guid.NewGuid();

        // A writer that bypasses the job row lock and takes attempt number 1 and token 1 first: the unique indexes are the backstop.
        probe.RunBefore(
            CommandProbe.InsertInto("PublishAttempts"),
            () => db.InsertAsync("PublishAttempts", PublishingDb.AttemptRow(job.JobId, rival, 1, 1, PublishingTestData.InstagramDestination)));

        ClaimResult result = await racing.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId), CancellationToken.None);

        Assert.False(result.IsClaimed);
        Assert.Equal(ClaimOutcome.LeaseHeld, result.Outcome);
        PublishAttemptRecord only = Assert.Single(await setup.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));
        Assert.Equal(rival, only.AttemptId);
        Assert.Equal(job, await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_TwoIndependentConnectionsFromTheSameRead_OnlyOneWinsAsync()
    {
        SqlPublishingStoreHarness harness = database.CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        PublishJobRecord current = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        var request = new TakeoverRequest(job.JobId, current.FencingToken, claim.AttemptId, current.Version, PublishEvent.LeaseExpiredReRunSafe, s_now.AddMinutes(11));

        TakeoverResult[] results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => Task.Run(() => harness.Jobs.TryTakeOverExpiredLeaseAsync(request, CancellationToken.None))));

        Assert.Single(results, result => result.IsTakenOver);
        Assert.All(results.Where(result => !result.IsTakenOver), result => Assert.Equal(TakeoverOutcome.StaleRead, result.Outcome));
        Assert.Equal(2, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.FencingToken);
    }

    [Fact]
    public async Task TryClaimAsync_ClaimAndOwnerEventBothQueuedOnTheJobRowLock_ExactlyOneOfThemChangesTheJobAsync()
    {
        SqlPublishingStoreHarness harness = database.CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await using HeldRowLock held = await HeldRowLock.AcquireAsync(database.ConnectionString, "PublishJobs", job.JobId);

        Task<ClaimResult> claim = Task.Run(() => harness.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId), CancellationToken.None));
        Task<StoreWriteResult> cancel = Task.Run(() => harness.Jobs.ApplyOwnerEventAsync(new OwnerStatusChange(job.JobId, PublishEvent.Cancel, job.Version, s_now), CancellationToken.None));
        await SqlBlocking.WaitUntilBlockedAsync(database.ConnectionString, Task.WhenAny(claim, cancel), "PublishJobs", expected: 2);
        await held.ReleaseAsync();
        ClaimResult claimResult = await claim;
        StoreWriteResult cancelResult = await cancel;

        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.True(claimResult.IsClaimed ^ cancelResult.IsOk, "Exactly one of the claim and the Owner cancel applies to the version both read.");
        Assert.Equal(claimResult.IsClaimed ? PublishStatus.Preparing : PublishStatus.Cancelled, stored.Status);
    }

    [Fact]
    public async Task Stores_RebuiltOverTheSameDatabase_ResumeAJobWithoutDuplicatingItsAttemptAsync()
    {
        SqlPublishingStoreHarness before = database.CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(before);
        PublishClaim claim = await PublishingTestData.ClaimAsync(before, job.JobId);

        // A new process has new store instances and new connections; the job, its claim and its attempt are all in the database.
        SqlPublishingStoreHarness restarted = database.CreateHarness();
        StoreWriteResult started = await restarted.Jobs.RecordPublishCallStartedAsync(claim, s_now.AddSeconds(1), CancellationToken.None);
        ClaimResult secondClaim = await restarted.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId, nowUtc: s_now.AddSeconds(2)), CancellationToken.None);

        Assert.True(started.IsOk);
        Assert.Equal(ClaimOutcome.LeaseHeld, secondClaim.Outcome);
        Assert.Single(await restarted.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));
    }

    [Fact]
    public async Task JobUpdates_ChangeTheStoredRowVersionSoAStaleReadIsDetectedAsync()
    {
        SqlPublishingStoreHarness harness = database.CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        PublishJobRecord claimed = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        Assert.True((await harness.Jobs.RecordPublishCallStartedAsync(claim, s_now.AddSeconds(1), CancellationToken.None)).IsOk);
        PublishJobRecord started = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        Assert.True(started.Version.Value > claimed.Version.Value);
        Assert.True(claimed.Version.Value > job.Version.Value);
    }

    [Fact]
    public async Task CreateAsync_DeliveryLinkWhilePurgeHoldsTheImageLock_WaitsThenFindsTheImagePurgedAsync()
    {
        SqlPublishingStoreHarness harness = database.CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval request = PublishingTestData.NewApproval(image);
        Assert.True((await harness.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);
        Assert.True((await harness.Approvals.WithdrawAsync(request.ApprovalId, s_now, CancellationToken.None)).IsChanged);
        var callbackEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCallback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var purgeRequest = new PurgeRequest(image.Id, s_now.AddDays(40), TimeSpan.FromDays(30));

        Task<PurgeResult> purge = harness.Purge.TryPurgeAsync(
            purgeRequest,
            async token =>
            {
                callbackEntered.SetResult();
                await releaseCallback.Task;
                return await harness.Images.DeleteContentAsync(image.Id, token);
            },
            CancellationToken.None);
        await callbackEntered.Task;
        var link = new NewDeliveryLink(Guid.NewGuid(), image.Id, request.ApprovalId, DeliveryTokenHash.FromBytes(new byte[32] { 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9 }), s_now, s_now.AddHours(2));
        Task<Result<DeliveryLinkRecord>> create = Task.Run(() => harness.Links.CreateAsync(link, CancellationToken.None));
        await SqlBlocking.WaitUntilBlockedAsync(database.ConnectionString, create, "PreparedImages");
        Assert.False(purge.IsCompleted);
        releaseCallback.SetResult();

        PurgeResult purged = await purge;
        Result<DeliveryLinkRecord> created = await create;

        Assert.Equal(PurgeOutcome.Purged, purged.Outcome);
        Assert.True(created.IsFailure);
        Assert.Null(await harness.Links.FindByTokenHashAsync(link.TokenHash, CancellationToken.None));
    }

    [Fact]
    public async Task TryPurgeAsync_JobInOutcomeUnknown_IsRetainedAndTheBytesAreKeptAsync()
    {
        SqlPublishingStoreHarness harness = database.CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval request = PublishingTestData.NewApproval(image);
        Assert.True((await harness.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);
        await PublishingTestData.RunToUnknownAsync(harness, request.JobId);
        bool deleteCalled = false;

        PurgeResult result = await harness.Purge.TryPurgeAsync(
            new PurgeRequest(image.Id, s_now.AddDays(400), TimeSpan.FromDays(30)),
            token =>
            {
                deleteCalled = true;
                return harness.Images.DeleteContentAsync(image.Id, token);
            },
            CancellationToken.None);

        Assert.Equal(PurgeOutcome.Retained, result.Outcome);
        Assert.False(deleteCalled);
        Assert.True((await harness.Images.OpenReadAsync(image.Id, CancellationToken.None)).IsSuccess);
    }
}
