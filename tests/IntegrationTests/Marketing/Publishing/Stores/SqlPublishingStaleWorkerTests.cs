using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Contracts;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// Stale worker rejection, a late response from a worker whose claim was taken over while its write was in flight, concurrent
/// completion, and the exits of a job whose publication outcome is unknown, against SQL Server. A task completion source holds the
/// in-flight write just before its first statement; nothing sleeps.
/// </summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingStaleWorkerTests(PublishingStoreDatabase database)
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    [Theory]
    [InlineData("takeover")]
    [InlineData("ownerEvent")]
    public async Task Writes_FromAClaimThatATakeoverOrOwnerEventSupersededAreLeaseLostAndChangeNothingAsync(string supersededBy)
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        var keys = new SnapshotKeys(request.ApprovalId, job.JobId, request.Snapshot.Content.PreparedImage.Id);
        PublishClaim old;
        if (supersededBy == "takeover")
        {
            old = await PublishingTestData.StartPublishingAsync(setup, job.JobId);
            Assert.True((await StoreFlows.TakeOverAsync(setup.Jobs, old, s_now.AddMinutes(11))).IsTakenOver);
        }
        else
        {
            old = await PublishingTestData.ClaimAsync(setup, job.JobId);
            Assert.True((await setup.Jobs.RecordOutcomeAsync(old, new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now.AddMinutes(1)), CancellationToken.None)).IsOk);
            PublishJobRecord scheduled = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
            Assert.True((await setup.Jobs.ApplyOwnerEventAsync(new OwnerStatusChange(job.JobId, PublishEvent.Hold, scheduled.Version, s_now.AddMinutes(2), HoldReason.PublishingDisabled), CancellationToken.None)).IsOk);
        }

        string before = await StoreSnapshot.TakeAsync(database.ConnectionString, keys);

        foreach (Func<Task<StoreWriteResult>> write in StaleWrites(setup.Jobs, old, s_now.AddMinutes(20)))
        {
            Assert.Equal(StoreWriteStatus.LeaseLost, (await write()).Status);
        }

        Assert.Equal(before, await StoreSnapshot.TakeAsync(database.ConnectionString, keys));
    }

    [Theory]
    [InlineData("callStart")]
    [InlineData("remoteIds")]
    [InlineData("outcome")]
    [InlineData("completion")]
    public async Task Write_InFlightWhileATakeoverAndAReconciliationClaimCommit_ArrivesLateIsLeaseLostAndChangesNothingAsync(string lateWrite)
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        var keys = new SnapshotKeys(request.ApprovalId, job.JobId, request.Snapshot.Content.PreparedImage.Id);
        PublishClaim old = lateWrite == "callStart"
            ? await PublishingTestData.ClaimAsync(setup, job.JobId)
            : await PublishingTestData.StartPublishingAsync(setup, job.JobId);
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new CommandProbe();
        probe.RunBefore(
            CommandProbe.LockRead("PublishJobs"),
            async () =>
            {
                arrived.SetResult();
                await resume.Task.WaitAsync(TimeSpan.FromSeconds(60));
            });
        SqlPublishingStoreHarness worker = database.CreateHarness(probe);
        Task<StoreWriteResult> inFlight = Task.Run(() => LateWrite(worker.Jobs, old, lateWrite)());
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(60));

        // While the old worker's write waits, the lease expires, a takeover commits and (when a call was started) a reconciliation claim commits.
        Assert.True((await StoreFlows.TakeOverAsync(setup.Jobs, old, s_now.AddMinutes(11))).IsTakenOver);
        if (lateWrite != "callStart")
        {
            await PublishingTestData.ReconciliationClaimAsync(setup, job.JobId, s_now.AddMinutes(12));
        }

        string committed = await StoreSnapshot.TakeAsync(database.ConnectionString, keys);
        resume.SetResult();
        StoreWriteResult result = await inFlight;

        Assert.Equal(StoreWriteStatus.LeaseLost, result.Status);
        Assert.Equal(committed, await StoreSnapshot.TakeAsync(database.ConnectionString, keys));
    }

    [Fact]
    public async Task CompletePublicationAsync_TwoContextsWithTheSameClaimReleasedTogether_ExactlyOneCompletesAndTheAuditEntryIsNotDuplicatedAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(setup, job.JobId);
        var barrier = new AsyncBarrier(2);

        StoreWriteResult[] results = await Task.WhenAll(
            Enumerable.Range(0, 2).Select(_ =>
            {
                var probe = new CommandProbe();
                probe.RunBefore(CommandProbe.LockRead("PublishJobs"), barrier.SignalAndWaitAsync);
                SqlPublishingStoreHarness contender = database.CreateHarness(probe);
                PublicationCompletion completion = PublicationCompletion.ForWorkerSuccess(claim, s_now.AddSeconds(30), null, "post-1", s_now.AddSeconds(30), Guid.NewGuid());
                return Task.Run(() => contender.Jobs.CompletePublicationAsync(completion, CancellationToken.None));
            }));

        Assert.Single(results, result => result.IsOk);
        Assert.Single(results, result => !result.IsOk);
        Assert.Single(await setup.Audit.ListForJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.Published, (await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
        Assert.Equal("post-1", (await setup.Evidence.GetAsync(request.ApprovalId, CancellationToken.None))!.RemotePublicationId);
    }

    [Fact]
    public async Task TryClaimAsync_JobInOutcomeUnknown_IsAnIllegalTransitionAndChangesNothingAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
        var keys = new SnapshotKeys(request.ApprovalId, job.JobId, request.Snapshot.Content.PreparedImage.Id);
        string before = await StoreSnapshot.TakeAsync(database.ConnectionString, keys);

        ClaimResult publish = await setup.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId, nowUtc: s_now.AddDays(1)), CancellationToken.None);
        ClaimResult preparation = await setup.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId, claimEvent: PublishEvent.ClaimForPreparation, nowUtc: s_now.AddDays(1)), CancellationToken.None);

        Assert.Equal(ClaimOutcome.IllegalTransition, publish.Outcome);
        Assert.Equal(ClaimOutcome.IllegalTransition, preparation.Outcome);
        Assert.Equal(before, await StoreSnapshot.TakeAsync(database.ConnectionString, keys));
    }

    [Fact]
    public async Task Writes_FromTheWorkerClaimThatSentTheCallAfterAnUncertainOutcome_CannotCompleteOrChangeAnythingWithoutReconciliationAsync()
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        PublishClaim original = await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
        var keys = new SnapshotKeys(request.ApprovalId, job.JobId, request.Snapshot.Content.PreparedImage.Id);
        string before = await StoreSnapshot.TakeAsync(database.ConnectionString, keys);
        DateTimeOffset later = s_now.AddMinutes(1);

        StoreWriteResult[] results =
        [
            await setup.Jobs.CompletePublicationAsync(PublicationCompletion.ForWorkerSuccess(original, later, new RemoteIdWrite(null, "post-1", null), "post-1", later, Guid.NewGuid()), CancellationToken.None),
            await setup.Jobs.RecordOutcomeAsync(original, new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PublicationRefusedRetry, later), CancellationToken.None),
            await setup.Jobs.RecordOutcomeAsync(original, new OutcomeWrite(AttemptOutcome.PlatformRejected, PublishEvent.PermanentFailure, later), CancellationToken.None),
            await setup.Jobs.RecordPublishCallStartedAsync(original, later, CancellationToken.None),
            await setup.Jobs.RecordRemoteIdsAsync(original, new RemoteIdWrite(null, "post-1", null), CancellationToken.None),
        ];

        Assert.All(results, result => Assert.False(result.IsOk));
        Assert.Equal(before, await StoreSnapshot.TakeAsync(database.ConnectionString, keys));
        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, (await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    [Theory]
    [InlineData(PublishEvent.Resume)]
    [InlineData(PublishEvent.Hold)]
    [InlineData(PublishEvent.Cancel)]
    [InlineData(PublishEvent.OwnerRetry)]
    public async Task ApplyOwnerEventAsync_OtherOwnerEventsOnAnOutcomeUnknownJob_AreRefusedAndChangeNothingAsync(PublishEvent ownerEvent)
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
        PublishJobRecord unknown = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        var keys = new SnapshotKeys(request.ApprovalId, job.JobId, request.Snapshot.Content.PreparedImage.Id);
        string before = await StoreSnapshot.TakeAsync(database.ConnectionString, keys);

        StoreWriteResult result = await setup.Jobs.ApplyOwnerEventAsync(new OwnerStatusChange(job.JobId, ownerEvent, unknown.Version, s_now.AddHours(1), HoldReason.PublishingDisabled), CancellationToken.None);

        Assert.False(result.IsOk);
        Assert.Equal(before, await StoreSnapshot.TakeAsync(database.ConnectionString, keys));
    }

    [Theory]
    [InlineData("reconcileMatched", PublishStatus.Published)]
    [InlineData("reconcileNoMatch", PublishStatus.Scheduled)]
    [InlineData("ownerPublished", PublishStatus.Published)]
    [InlineData("ownerNotPublished", PublishStatus.Cancelled)]
    public async Task OutcomeUnknownJob_LeavesOnlyThroughReconciliationOrOwnerResolutionAsync(string exit, PublishStatus expected)
    {
        SqlPublishingStoreHarness setup = database.CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(setup);
        await PublishingTestData.RunToUnknownAsync(setup, job.JobId);
        PublishJobRecord unknown = Assert.IsType<PublishJobRecord>(await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        DateTimeOffset at = s_now.AddHours(1);
        StoreWriteResult result;
        switch (exit)
        {
            case "reconcileMatched":
                PublishClaim matchClaim = await PublishingTestData.ReconciliationClaimAsync(setup, job.JobId, at);
                result = await setup.Jobs.CompletePublicationAsync(PublicationCompletion.ForReconciliationMatch(matchClaim, at, new RemoteIdWrite(null, "post-1", null), "post-1", s_now.AddSeconds(3), Guid.NewGuid()), CancellationToken.None);
                break;
            case "reconcileNoMatch":
                PublishClaim noMatchClaim = await PublishingTestData.ReconciliationClaimAsync(setup, job.JobId, at);
                result = await setup.Jobs.RecordReconciledNoMatchAsync(noMatchClaim, new ReconciledNoMatchWrite(at), CancellationToken.None);
                break;
            case "ownerPublished":
                result = await setup.Jobs.CompletePublicationAsync(PublicationCompletion.ForOwnerConfirmed(job.JobId, unknown.Version, at, Guid.NewGuid(), Guid.NewGuid(), "https://example.test/p/1", null), CancellationToken.None);
                break;
            default:
                result = await setup.Jobs.ApplyOwnerEventAsync(new OwnerStatusChange(job.JobId, PublishEvent.OwnerResolvedNotPublished, unknown.Version, at), CancellationToken.None);
                break;
        }

        Assert.True(result.IsOk, result.Message);
        Assert.Equal(expected, (await setup.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    private static IEnumerable<Func<Task<StoreWriteResult>>> StaleWrites(IPublishJobStore jobs, PublishClaim claim, DateTimeOffset at)
    {
        yield return () => jobs.RecordPublishCallStartedAsync(claim, at, CancellationToken.None);
        yield return () => jobs.RecordRemoteIdsAsync(claim, new RemoteIdWrite("container-1", "post-1", null), CancellationToken.None);
        yield return () => jobs.RecordOutcomeAsync(claim, new OutcomeWrite(AttemptOutcome.TimeoutAfterSend, PublishEvent.Uncertain, at), CancellationToken.None);
        yield return () => jobs.RecordOutcomeAsync(claim, new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, at), CancellationToken.None);
        yield return () => jobs.RecordReconciledNoMatchAsync(claim, new ReconciledNoMatchWrite(at), CancellationToken.None);
        yield return () => jobs.CompletePublicationAsync(PublicationCompletion.ForWorkerSuccess(claim, at, new RemoteIdWrite(null, "post-1", null), "post-1", at, Guid.NewGuid()), CancellationToken.None);
    }

    private static Func<Task<StoreWriteResult>> LateWrite(IPublishJobStore jobs, PublishClaim claim, string kind)
    {
        DateTimeOffset at = s_now.AddSeconds(30);
        return kind switch
        {
            "callStart" => () => jobs.RecordPublishCallStartedAsync(claim, at, CancellationToken.None),
            "remoteIds" => () => jobs.RecordRemoteIdsAsync(claim, new RemoteIdWrite("container-1", "post-1", null), CancellationToken.None),
            "outcome" => () => jobs.RecordOutcomeAsync(claim, new OutcomeWrite(AttemptOutcome.TimeoutAfterSend, PublishEvent.Uncertain, at), CancellationToken.None),
            _ => () => jobs.CompletePublicationAsync(PublicationCompletion.ForWorkerSuccess(claim, at, new RemoteIdWrite(null, "post-1", null), "post-1", at, Guid.NewGuid()), CancellationToken.None),
        };
    }
}
