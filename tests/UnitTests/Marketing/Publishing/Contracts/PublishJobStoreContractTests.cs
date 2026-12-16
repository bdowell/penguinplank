using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>
/// The behavior every <see cref="IPublishJobStore"/> must have: exclusive claims, fencing, takeover protection, atomic
/// composite writes and the single automatic repeat. The in-memory subclass runs these now; the SQL Server store runs
/// the same tests when it is added.
/// </summary>
public abstract class PublishJobStoreContractTests
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    protected abstract IPublishingStoreHarness CreateHarness();

    [Fact]
    public async Task TryClaimAsync_ScheduledJob_ReturnsClaimWithNewFencingTokenAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        ClaimRequest request = PublishingTestData.Claim(job.JobId);

        ClaimResult result = await harness.Jobs.TryClaimAsync(request, CancellationToken.None);

        PublishClaim claim = Assert.IsType<PublishClaim>(result.Claim);
        Assert.Equal(1, claim.FencingToken);
        Assert.Equal(request.NewAttemptId, claim.AttemptId);
        Assert.Equal(PublishStatus.Preparing, result.JobStatus);
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(result.Attempt);
        Assert.Equal(1, attempt.AttemptNumber);
        Assert.Equal(AttemptOutcome.Pending, attempt.Outcome);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(1, stored.FencingToken);
        Assert.Equal(request.NewAttemptId, stored.CurrentAttemptId);
        Assert.Equal(s_now + PublishingTestData.Lease, stored.LeaseExpiresAtUtc);
    }

    [Fact]
    public async Task TryClaimAsync_LeaseHeldByAnotherWorker_ReturnsLeaseHeldAndChangesNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await PublishingTestData.ClaimAsync(harness, job.JobId);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        ClaimResult second = await harness.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId, nowUtc: s_now.AddMinutes(1)), CancellationToken.None);

        Assert.Equal(ClaimOutcome.LeaseHeld, second.Outcome);
        Assert.Null(second.Claim);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public async Task TryClaimAsync_EightConcurrentClaimers_ExactlyOneClaimsAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);

        ClaimResult[] results = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => Task.Run(() => harness.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId), CancellationToken.None))));

        Assert.Single(results, result => result.IsClaimed);
        Assert.All(results.Where(result => !result.IsClaimed), result => Assert.Equal(ClaimOutcome.LeaseHeld, result.Outcome));
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(1, stored.FencingToken);
        Assert.Single(await harness.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));
        Assert.Equal(request.JobId, stored.JobId);
    }

    [Fact]
    public async Task TryClaimAsync_HeldJob_ReturnsIllegalTransitionAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval request = PublishingTestData.NewApproval(image, initialStatus: PublishStatus.Held, holdReason: HoldReason.PublishingDisabled);
        Assert.True((await harness.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);

        ClaimResult result = await harness.Jobs.TryClaimAsync(PublishingTestData.Claim(request.JobId), CancellationToken.None);

        Assert.Equal(ClaimOutcome.IllegalTransition, result.Outcome);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(request.JobId, CancellationToken.None));
        Assert.Equal(0, stored.FencingToken);
        Assert.Equal(PublishStatus.Held, stored.Status);
    }

    [Fact]
    public async Task TryClaimAsync_UnknownJob_ReturnsNotFoundAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();

        ClaimResult result = await harness.Jobs.TryClaimAsync(PublishingTestData.Claim(Guid.NewGuid()), CancellationToken.None);

        Assert.Equal(ClaimOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task TryClaimAsync_BeforeNextAttemptTime_ReturnsNotDueThenClaimsAfterwardsAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim first = await PublishingTestData.ClaimAsync(harness, job.JobId);
        DateTimeOffset retryAt = s_now.AddMinutes(30);
        var retry = new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now.AddMinutes(1), nextAttemptAtUtc: retryAt);
        Assert.True((await harness.Jobs.RecordOutcomeAsync(first, retry, CancellationToken.None)).IsOk);

        ClaimResult early = await harness.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId, nowUtc: s_now.AddMinutes(10)), CancellationToken.None);
        ClaimResult due = await harness.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId, nowUtc: retryAt), CancellationToken.None);

        Assert.Equal(ClaimOutcome.NotDue, early.Outcome);
        Assert.True(due.IsClaimed);
        Assert.Equal(2, due.Claim!.FencingToken);
        Assert.Equal(2, due.Attempt!.AttemptNumber);
    }

    [Fact]
    public async Task TryClaimAsync_TwoDifferentJobs_ClaimIndependentlyAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord facebookJob) = await PublishingTestData.CreateJobAsync(harness, PublishingPlatform.Facebook, imageSeed: 1);
        (_, PublishJobRecord instagramJob) = await PublishingTestData.CreateJobAsync(harness, PublishingPlatform.Instagram, imageSeed: 2);

        PublishClaim facebook = await PublishingTestData.ClaimAsync(harness, facebookJob.JobId, PublishingPlatform.Facebook);
        PublishClaim instagram = await PublishingTestData.ClaimAsync(harness, instagramJob.JobId, PublishingPlatform.Instagram);

        Assert.Equal(1, facebook.FencingToken);
        Assert.Equal(1, instagram.FencingToken);
        Assert.Equal(PublishStatus.Preparing, (await harness.Jobs.GetJobAsync(facebookJob.JobId, CancellationToken.None))!.Status);
        Assert.Equal(PublishStatus.Preparing, (await harness.Jobs.GetJobAsync(instagramJob.JobId, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task RecordPublishCallStartedAsync_ValidClaim_WritesTimestampAndStatusTogetherAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        DateTimeOffset startedAt = s_now.AddSeconds(30);

        StoreWriteResult result = await harness.Jobs.RecordPublishCallStartedAsync(claim, startedAt, CancellationToken.None);

        Assert.True(result.IsOk);
        Assert.Equal(PublishStatus.Publishing, result.JobStatus);
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
        Assert.Equal(startedAt, attempt.PublishCallStartedAtUtc);
        Assert.True(attempt.HasOutstandingPublishCall);
        Assert.Equal(PublishStatus.Publishing, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task RecordPublishCallStartedAsync_StaleClaim_LeaseLostWithNeitherChangeAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        PublishClaim stale = claim with { FencingToken = claim.FencingToken + 1 };

        StoreWriteResult result = await harness.Jobs.RecordPublishCallStartedAsync(stale, s_now.AddSeconds(1), CancellationToken.None);

        Assert.Equal(StoreWriteStatus.LeaseLost, result.Status);
        Assert.Null((await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.PublishCallStartedAtUtc);
        Assert.Equal(PublishStatus.Preparing, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task RecordPublishCallStartedAsync_ExpiredLease_LeaseLostWithNeitherChangeAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);

        StoreWriteResult result = await harness.Jobs.RecordPublishCallStartedAsync(claim, claim.LeaseExpiresAtUtc, CancellationToken.None);

        Assert.Equal(StoreWriteStatus.LeaseLost, result.Status);
        Assert.Null((await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.PublishCallStartedAtUtc);
        Assert.Equal(PublishStatus.Preparing, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task RecordPublishCallStartedAsync_CalledTwice_SecondIsRefusedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);

        StoreWriteResult second = await harness.Jobs.RecordPublishCallStartedAsync(claim, s_now.AddSeconds(2), CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Conflict, second.Status);
        Assert.Equal(s_now.AddSeconds(1), (await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.PublishCallStartedAtUtc);
    }

    [Fact]
    public async Task Writes_AfterANewerClaim_ReturnLeaseLostForEveryOperationAndChangeNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim first = await PublishingTestData.ClaimAsync(harness, job.JobId);
        var retry = new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now.AddMinutes(1));
        Assert.True((await harness.Jobs.RecordOutcomeAsync(first, retry, CancellationToken.None)).IsOk);
        PublishClaim second = await PublishingTestData.ClaimAsync(harness, job.JobId, nowUtc: s_now.AddMinutes(2));
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult callStart = await harness.Jobs.RecordPublishCallStartedAsync(first, s_now.AddMinutes(3), CancellationToken.None);
        StoreWriteResult remoteIds = await harness.Jobs.RecordRemoteIdsAsync(first, new RemoteIdWrite("container-1", null, null), CancellationToken.None);
        StoreWriteResult outcome = await harness.Jobs.RecordOutcomeAsync(first, new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now.AddMinutes(3)), CancellationToken.None);
        StoreWriteResult noMatch = await harness.Jobs.RecordReconciledNoMatchAsync(first, new ReconciledNoMatchWrite(s_now.AddMinutes(3)), CancellationToken.None);

        Assert.All([callStart, remoteIds, outcome, noMatch], result => Assert.Equal(StoreWriteStatus.LeaseLost, result.Status));
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(2, second.FencingToken);
    }

    [Fact]
    public async Task Writes_WithUninitialisedOrMismatchedClaim_ReturnLeaseLostAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        var outcome = new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now.AddMinutes(1));
        PublishClaim[] bad =
        [
            new PublishClaim(job.JobId, Guid.Empty, 0, claim.LeaseExpiresAtUtc),
            new PublishClaim(job.JobId, claim.AttemptId, 0, claim.LeaseExpiresAtUtc),
            new PublishClaim(job.JobId, Guid.Empty, claim.FencingToken, claim.LeaseExpiresAtUtc),
            new PublishClaim(job.JobId, Guid.NewGuid(), claim.FencingToken, claim.LeaseExpiresAtUtc),
            new PublishClaim(Guid.Empty, claim.AttemptId, claim.FencingToken, claim.LeaseExpiresAtUtc),
        ];

        foreach (PublishClaim candidate in bad)
        {
            StoreWriteResult result = await harness.Jobs.RecordOutcomeAsync(candidate, outcome, CancellationToken.None);
            Assert.Equal(StoreWriteStatus.LeaseLost, result.Status);
        }

        Assert.Equal(PublishStatus.Preparing, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task Writes_UninitialisedClaimAgainstANeverClaimedJob_ReturnLeaseLostAndChangeNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        Assert.Equal(0, job.FencingToken);
        Assert.Null(job.CurrentAttemptId);
        var uninitialised = new PublishClaim(job.JobId, Guid.Empty, 0, s_now.AddMinutes(10));

        StoreWriteResult callStart = await harness.Jobs.RecordPublishCallStartedAsync(uninitialised, s_now, CancellationToken.None);
        StoreWriteResult remoteIds = await harness.Jobs.RecordRemoteIdsAsync(uninitialised, new RemoteIdWrite("container-1", null, null), CancellationToken.None);
        StoreWriteResult outcome = await harness.Jobs.RecordOutcomeAsync(uninitialised, new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now), CancellationToken.None);
        StoreWriteResult noMatch = await harness.Jobs.RecordReconciledNoMatchAsync(uninitialised, new ReconciledNoMatchWrite(s_now), CancellationToken.None);

        Assert.All([callStart, remoteIds, outcome, noMatch], result => Assert.Equal(StoreWriteStatus.LeaseLost, result.Status));
        Assert.Equal(job, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Empty(await harness.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));
    }

    [Fact]
    public async Task ApplyOwnerEventAsync_IncrementsTheFencingToken_SoAStaleWorkerWriteReturnsLeaseLostAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        Assert.True((await harness.Jobs.RecordOutcomeAsync(claim, new OutcomeWrite(AttemptOutcome.Succeeded, PublishEvent.ContainerReady, s_now.AddMinutes(1)), CancellationToken.None)).IsOk);
        PublishJobRecord scheduled = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult cancelled = await harness.Jobs.ApplyOwnerEventAsync(
            new OwnerStatusChange(job.JobId, PublishEvent.Cancel, scheduled.Version, s_now.AddMinutes(2)),
            CancellationToken.None);
        PublishJobRecord afterOwner = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        StoreWriteResult callStart = await harness.Jobs.RecordPublishCallStartedAsync(claim, s_now.AddMinutes(3), CancellationToken.None);
        StoreWriteResult remoteIds = await harness.Jobs.RecordRemoteIdsAsync(claim, new RemoteIdWrite("container-1", null, null), CancellationToken.None);
        StoreWriteResult outcome = await harness.Jobs.RecordOutcomeAsync(claim, new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now.AddMinutes(3)), CancellationToken.None);

        Assert.True(cancelled.IsOk);
        Assert.Equal(claim.FencingToken + 1, afterOwner.FencingToken);
        Assert.All([callStart, remoteIds, outcome], result => Assert.Equal(StoreWriteStatus.LeaseLost, result.Status));
        Assert.Equal(afterOwner, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public async Task RecordRemoteIdsAsync_ValuesWrittenOnce_AreDurableAndWriteOnceAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        var ids = new RemoteIdWrite("container-1", "post-1", "https://example.test/p/1");

        StoreWriteResult first = await harness.Jobs.RecordRemoteIdsAsync(claim, ids, CancellationToken.None);
        StoreWriteResult same = await harness.Jobs.RecordRemoteIdsAsync(claim, ids, CancellationToken.None);
        StoreWriteResult different = await harness.Jobs.RecordRemoteIdsAsync(claim, new RemoteIdWrite(null, "post-2", null), CancellationToken.None);

        Assert.True(first.IsOk);
        Assert.True(same.IsOk);
        Assert.Equal(StoreWriteStatus.Conflict, different.Status);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal("container-1", stored.RemoteContainerId);
        Assert.Equal("post-1", stored.RemotePostId);
        Assert.Equal("https://example.test/p/1", stored.RemotePostUrl);
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
        Assert.Equal("post-1", attempt.RemotePostId);
        Assert.Equal("container-1", attempt.RemoteContainerId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecordOutcomeAsync_EventThatLeadsToPublished_IsInvalidAndChangesNothingAsync(bool withRemoteIds)
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        RemoteIdWrite? ids = withRemoteIds ? new RemoteIdWrite(null, "post-1", "https://example.test/p/1") : null;
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.RecordOutcomeAsync(
            claim,
            new OutcomeWrite(AttemptOutcome.Succeeded, PublishEvent.RemoteIdConfirmed, s_now.AddSeconds(20), remoteIds: ids),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Invalid, result.Status);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.Pending, (await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.Outcome);
    }

    [Fact]
    public async Task ApplyOwnerEventAsync_OwnerResolvedPublished_IsInvalidBecauseCompletionGoesThroughCompletePublicationAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        PublishJobRecord unknown = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.ApplyOwnerEventAsync(
            new OwnerStatusChange(job.JobId, PublishEvent.OwnerResolvedPublished, unknown.Version, s_now.AddHours(1)),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Invalid, result.Status);
        Assert.Equal(unknown, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }
    [Fact]
    public async Task RecordOutcomeAsync_PublishedWithoutAnyRemoteId_IsInvalidAndChangesNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);

        StoreWriteResult result = await harness.Jobs.RecordOutcomeAsync(
            claim,
            new OutcomeWrite(AttemptOutcome.Succeeded, PublishEvent.RemoteIdConfirmed, s_now.AddSeconds(20)),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Invalid, result.Status);
        Assert.Equal(PublishStatus.Publishing, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
        Assert.Equal(AttemptOutcome.Pending, (await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.Outcome);
    }

    [Fact]
    public async Task RecordOutcomeAsync_PublicationEventForAnAttemptThatNeverSentACall_IsInvalidAndChangesNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.RecordOutcomeAsync(
            claim,
            new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PublicationRefusedRetry, s_now.AddSeconds(20)),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Invalid, result.Status);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.Pending, (await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.Outcome);
    }

    [Fact]
    public async Task RecordOutcomeAsync_PreparationEventForAnAttemptThatSentACall_IsInvalidAndChangesNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.RecordOutcomeAsync(
            claim,
            new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now.AddSeconds(20)),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Invalid, result.Status);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }

    [Theory]
    [InlineData(AttemptOutcome.TransientFailure, PublishEvent.PublicationRefusedRetry)]
    [InlineData(AttemptOutcome.RateLimited, PublishEvent.PublicationRetriesExhausted)]
    [InlineData(AttemptOutcome.PlatformRejected, PublishEvent.PermanentFailure)]
    public async Task RecordOutcomeAsync_RemotePostIdAlreadyStored_RefusesRetryAndGiveUpEventsAndChangesNothingAsync(AttemptOutcome outcome, PublishEvent statusEvent)
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        Assert.True((await harness.Jobs.RecordRemoteIdsAsync(claim, new RemoteIdWrite(null, "post-1", null), CancellationToken.None)).IsOk);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.RecordOutcomeAsync(claim, new OutcomeWrite(outcome, statusEvent, s_now.AddSeconds(20)), CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Invalid, result.Status);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.Pending, (await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.Outcome);
    }

    [Theory]
    [MemberData(nameof(OutcomeEventCases))]
    public async Task RecordOutcomeAsync_EveryOutcomeAndEventPair_IsAppliedOnlyWhenTheyBelongTogetherAsync(AttemptOutcome outcome, PublishEvent statusEvent, bool publishCallStarted)
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = publishCallStarted
            ? await PublishingTestData.StartPublishingAsync(harness, job.JobId)
            : await PublishingTestData.ClaimAsync(harness, job.JobId);
        PublishJobRecord jobBefore = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        PublishAttemptRecord attemptBefore = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
        RemoteIdWrite? remoteIds = statusEvent == PublishEvent.RemoteIdConfirmed ? new RemoteIdWrite(null, "post-1", null) : null;
        OutcomeWrite write;
        try
        {
            write = new OutcomeWrite(outcome, statusEvent, s_now.AddSeconds(20), HoldReason.PublishingDisabled, remoteIds: remoteIds);
        }
        catch (ArgumentException)
        {
            Assert.False(ExpectedPossible(outcome, statusEvent), "A pair that belongs together must be constructible.");
            return;
        }

        StoreWriteResult result = await harness.Jobs.RecordOutcomeAsync(claim, write, CancellationToken.None);

        if (ExpectedAllowed(outcome, statusEvent, publishCallStarted))
        {
            Assert.True(result.IsOk, result.Message);
            Assert.Equal(outcome, (await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.Outcome);
        }
        else
        {
            // The events that lead to Published are never applied through an outcome write (CompletePublicationAsync owns them),
            // and every other pair that does not belong together is refused by the pair check, so the status is always Invalid.
            Assert.Equal(StoreWriteStatus.Invalid, result.Status);
            Assert.Equal(jobBefore, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
            Assert.Equal(attemptBefore, await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
        }
    }

    [Theory]
    [InlineData(AttemptOutcome.TimeoutAfterSend)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend)]
    [InlineData(AttemptOutcome.OutcomeUnknown)]
    public async Task RecordOutcomeAsync_UncertainOutcomeAfterASentCall_MovesOnlyToOutcomeUnknownAsync(AttemptOutcome outcome)
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);

        StoreWriteResult result = await harness.Jobs.RecordOutcomeAsync(claim, new OutcomeWrite(outcome, PublishEvent.Uncertain, s_now.AddSeconds(20)), CancellationToken.None);

        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, result.JobStatus);
        StoreWriteResult again = await harness.Jobs.RecordOutcomeAsync(claim, new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PublicationRefusedRetry, s_now.AddSeconds(30)), CancellationToken.None);
        Assert.False(again.IsOk);
        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    /// <summary>Every outcome with every event, for a pre-send and a sent-call attempt.</summary>
    /// <returns>The cases.</returns>
    public static TheoryData<AttemptOutcome, PublishEvent, bool> OutcomeEventCases()
    {
        var cases = new TheoryData<AttemptOutcome, PublishEvent, bool>();
        foreach (AttemptOutcome outcome in Enum.GetValues<AttemptOutcome>())
        {
            foreach (PublishEvent statusEvent in Enum.GetValues<PublishEvent>())
            {
                cases.Add(outcome, statusEvent, true);
                cases.Add(outcome, statusEvent, false);
            }
        }

        return cases;
    }

    /// <summary>The allowed pairs, written out independently of <see cref="OutcomeEventPairing"/>.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <param name="statusEvent">The event.</param>
    /// <param name="publishCallStarted">Whether the attempt sent its publish call.</param>
    /// <returns>Whether the contract applies the pair to a job in the matching state.</returns>
    private static bool ExpectedAllowed(AttemptOutcome outcome, PublishEvent statusEvent, bool publishCallStarted)
    {
        AttemptOutcome[] refusals = [AttemptOutcome.TransientFailure, AttemptOutcome.RateLimited];
        AttemptOutcome[] rejections = [AttemptOutcome.PlatformRejected, AttemptOutcome.InvalidToken];
        AttemptOutcome[] uncertain = [AttemptOutcome.TimeoutAfterSend, AttemptOutcome.ConnectionLostAfterSend, AttemptOutcome.OutcomeUnknown];
        if (publishCallStarted)
        {
            return (uncertain.Contains(outcome) && statusEvent == PublishEvent.Uncertain)
                || (refusals.Contains(outcome) && statusEvent is PublishEvent.PublicationRefusedRetry or PublishEvent.PublicationRetriesExhausted)
                || (rejections.Contains(outcome) && statusEvent == PublishEvent.PermanentFailure);
        }

        return (outcome == AttemptOutcome.Succeeded && statusEvent == PublishEvent.ContainerReady)
            || (refusals.Contains(outcome) && statusEvent is PublishEvent.PreparationRetry or PublishEvent.PreparationRetriesExhausted)
            || (rejections.Contains(outcome) && statusEvent == PublishEvent.PermanentFailure)
            || ((refusals.Contains(outcome) || rejections.Contains(outcome)) && statusEvent is PublishEvent.Hold or PublishEvent.Invalidated);
    }

    /// <summary>Whether some attempt state allows the pair, so an outcome write can be constructed with it.</summary>
    private static bool ExpectedPossible(AttemptOutcome outcome, PublishEvent statusEvent) =>
        ExpectedAllowed(outcome, statusEvent, publishCallStarted: true)
        || ExpectedAllowed(outcome, statusEvent, publishCallStarted: false)
        || (outcome == AttemptOutcome.Succeeded && statusEvent == PublishEvent.ReconcileMatched);

    [Fact]
    public async Task RecordOutcomeAsync_SecondOutcomeForSameAttempt_IsRefusedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        var retry = new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now.AddMinutes(1));
        Assert.True((await harness.Jobs.RecordOutcomeAsync(claim, retry, CancellationToken.None)).IsOk);

        StoreWriteResult second = await harness.Jobs.RecordOutcomeAsync(claim, retry, CancellationToken.None);

        Assert.False(second.IsOk);
        Assert.Equal(PublishStatus.Scheduled, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task RecordOutcomeAsync_HoldWithoutReason_IsInvalid_AndExhaustionImpliesRetriesExhaustedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);

        StoreWriteResult withoutReason = await harness.Jobs.RecordOutcomeAsync(
            claim,
            new OutcomeWrite(AttemptOutcome.PlatformRejected, PublishEvent.Hold, s_now.AddMinutes(1)),
            CancellationToken.None);
        StoreWriteResult exhausted = await harness.Jobs.RecordOutcomeAsync(
            claim,
            new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetriesExhausted, s_now.AddMinutes(1)),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Invalid, withoutReason.Status);
        Assert.True(exhausted.IsOk);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.Held, stored.Status);
        Assert.Equal(HoldReason.RetriesExhausted, stored.HoldReason);
    }

    [Fact]
    public async Task RecordOutcomeAsync_PermanentFailure_SetsFailedTimeAndRedactsDetailAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        DateTimeOffset failedAt = s_now.AddMinutes(1);

        StoreWriteResult result = await harness.Jobs.RecordOutcomeAsync(
            claim,
            new OutcomeWrite(AttemptOutcome.PlatformRejected, PublishEvent.PermanentFailure, failedAt, detail: "rejected access_token=FAKE-TOKEN-VALUE-1234567890"),
            CancellationToken.None);

        Assert.True(result.IsOk);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.Failed, stored.Status);
        Assert.Equal(failedAt, stored.FailedAtUtc);
        Assert.DoesNotContain("FAKE-TOKEN-VALUE", stored.LastErrorRedacted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_NoCallStarted_SettlesAttemptAsTransientAndFencesTheOldWorkerAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim oldClaim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        TakeoverRequest request = await BuildTakeoverAsync(harness, job.JobId, s_now.AddMinutes(11));

        TakeoverResult result = await harness.Jobs.TryTakeOverExpiredLeaseAsync(request, CancellationToken.None);

        Assert.Equal(TakeoverOutcome.TakenOver, result.Outcome);
        Assert.Equal(PublishEvent.LeaseExpiredReRunSafe, request.TakeoverEvent);
        Assert.Equal(PublishStatus.Scheduled, result.JobStatus);
        Assert.Equal(2, result.NewFencingToken);
        Assert.Equal(AttemptOutcome.Pending, result.AbandonedAttempt!.Outcome);
        PublishAttemptRecord settled = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, oldClaim.AttemptId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.TransientFailure, settled.Outcome);
        StoreWriteResult stale = await harness.Jobs.RecordOutcomeAsync(
            oldClaim,
            new OutcomeWrite(AttemptOutcome.Succeeded, PublishEvent.ContainerReady, s_now.AddMinutes(12)),
            CancellationToken.None);
        Assert.Equal(StoreWriteStatus.LeaseLost, stale.Status);
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_CallStarted_MovesToOutcomeUnknownNeverToReRunAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim oldClaim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        TakeoverRequest request = await BuildTakeoverAsync(harness, job.JobId, s_now.AddMinutes(11));

        TakeoverResult result = await harness.Jobs.TryTakeOverExpiredLeaseAsync(request, CancellationToken.None);

        Assert.Equal(PublishEvent.LeaseExpiredOutcomeUnknown, request.TakeoverEvent);
        Assert.Equal(TakeoverOutcome.TakenOver, result.Outcome);
        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, result.JobStatus);
        Assert.Equal(AttemptOutcome.OutcomeUnknown, (await harness.Jobs.GetAttemptAsync(job.JobId, oldClaim.AttemptId, CancellationToken.None))!.Outcome);
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_OriginalWorkerWroteAfterTheRead_IsRefusedAsStaleAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        TakeoverRequest staleDecision = await BuildTakeoverAsync(harness, job.JobId, s_now.AddMinutes(11));
        Assert.Equal(PublishEvent.LeaseExpiredReRunSafe, staleDecision.TakeoverEvent);
        Assert.True((await harness.Jobs.RecordPublishCallStartedAsync(claim, s_now.AddMinutes(9), CancellationToken.None)).IsOk);

        TakeoverResult result = await harness.Jobs.TryTakeOverExpiredLeaseAsync(staleDecision, CancellationToken.None);

        Assert.Equal(TakeoverOutcome.StaleRead, result.Outcome);
        Assert.Equal(PublishStatus.Publishing, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
        Assert.Equal(AttemptOutcome.Pending, (await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.Outcome);
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_OriginalWorkerCommittedAContainerIdAfterTheRead_IsRefusedByTheVersionCheckAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        TakeoverRequest staleDecision = await BuildTakeoverAsync(harness, job.JobId, s_now.AddMinutes(11));
        Assert.True((await harness.Jobs.RecordRemoteIdsAsync(claim, new RemoteIdWrite("container-1", null, null), CancellationToken.None)).IsOk);

        TakeoverResult result = await harness.Jobs.TryTakeOverExpiredLeaseAsync(staleDecision, CancellationToken.None);

        Assert.Equal(TakeoverOutcome.StaleRead, result.Outcome);
        Assert.Equal(1, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.FencingToken);
        Assert.Equal("container-1", (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.RemoteContainerId);
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_ReRunEventForAStartedCall_IsRefusedEvenWithCurrentVersionAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        PublishJobRecord current = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        var request = new TakeoverRequest(job.JobId, current.FencingToken, current.CurrentAttemptId!.Value, current.Version, PublishEvent.LeaseExpiredReRunSafe, s_now.AddMinutes(11));

        TakeoverResult result = await harness.Jobs.TryTakeOverExpiredLeaseAsync(request, CancellationToken.None);

        Assert.Equal(TakeoverOutcome.StaleRead, result.Outcome);
        Assert.Equal(PublishStatus.Publishing, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_LeaseNotExpired_IsRefusedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await PublishingTestData.ClaimAsync(harness, job.JobId);
        TakeoverRequest request = await BuildTakeoverAsync(harness, job.JobId, s_now.AddMinutes(5));

        TakeoverResult result = await harness.Jobs.TryTakeOverExpiredLeaseAsync(request, CancellationToken.None);

        Assert.Equal(TakeoverOutcome.LeaseNotExpired, result.Outcome);
        Assert.Equal(1, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.FencingToken);
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_TwoTakeoversFromTheSameRead_OnlyTheFirstWinsAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await PublishingTestData.ClaimAsync(harness, job.JobId);
        TakeoverRequest request = await BuildTakeoverAsync(harness, job.JobId, s_now.AddMinutes(11));

        TakeoverResult first = await harness.Jobs.TryTakeOverExpiredLeaseAsync(request, CancellationToken.None);
        TakeoverResult second = await harness.Jobs.TryTakeOverExpiredLeaseAsync(request, CancellationToken.None);

        Assert.Equal(TakeoverOutcome.TakenOver, first.Outcome);
        Assert.Equal(TakeoverOutcome.StaleRead, second.Outcome);
        Assert.Equal(2, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.FencingToken);
    }

    [Fact]
    public async Task RecordReconciledNoMatchAsync_UnknownJob_RecordsOutcomeAndSchedulesTheRepeatTogetherAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim original = await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        PublishClaim reconcile = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, s_now.AddHours(1));

        StoreWriteResult result = await harness.Jobs.RecordReconciledNoMatchAsync(reconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None);

        Assert.True(result.IsOk);
        Assert.Equal(PublishStatus.Scheduled, result.JobStatus);
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, original.AttemptId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.ReconciledNoMatch, attempt.Outcome);
        Assert.Equal(PublishStatus.Scheduled, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
        Assert.Equal(2, reconcile.FencingToken);
    }

    [Fact]
    public async Task RecordReconciledNoMatchAsync_SecondNoMatchForSameJobAndDestination_ReturnsRepeatBudgetSpentAndChangesNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        PublishClaim firstReconcile = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, s_now.AddHours(1));
        Assert.True((await harness.Jobs.RecordReconciledNoMatchAsync(firstReconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None)).IsOk);
        PublishClaim repeat = await PublishingTestData.RunToUnknownAsync(harness, job.JobId, nowUtc: s_now.AddHours(2));
        PublishClaim secondReconcile = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, s_now.AddHours(3));
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult second = await harness.Jobs.RecordReconciledNoMatchAsync(secondReconcile, new ReconciledNoMatchWrite(s_now.AddHours(3)), CancellationToken.None);

        Assert.Equal(StoreWriteStatus.RepeatBudgetSpent, second.Status);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, before.Status);
        Assert.Equal(AttemptOutcome.TimeoutAfterSend, (await harness.Jobs.GetAttemptAsync(job.JobId, repeat.AttemptId, CancellationToken.None))!.Outcome);
    }

    [Fact]
    public async Task RecordReconciledNoMatchAsync_SeparateJobs_EachHasItsOwnRepeatBudgetAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord facebookJob) = await PublishingTestData.CreateJobAsync(harness, PublishingPlatform.Facebook, imageSeed: 1);
        (_, PublishJobRecord instagramJob) = await PublishingTestData.CreateJobAsync(harness, PublishingPlatform.Instagram, imageSeed: 2);
        await PublishingTestData.RunToUnknownAsync(harness, facebookJob.JobId, PublishingPlatform.Facebook);
        await PublishingTestData.RunToUnknownAsync(harness, instagramJob.JobId, PublishingPlatform.Instagram);
        PublishClaim facebookReconcile = await PublishingTestData.ReconciliationClaimAsync(harness, facebookJob.JobId, s_now.AddHours(1));
        PublishClaim instagramReconcile = await PublishingTestData.ReconciliationClaimAsync(harness, instagramJob.JobId, s_now.AddHours(1));

        StoreWriteResult facebook = await harness.Jobs.RecordReconciledNoMatchAsync(facebookReconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None);
        StoreWriteResult instagram = await harness.Jobs.RecordReconciledNoMatchAsync(instagramReconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None);

        Assert.True(facebook.IsOk);
        Assert.True(instagram.IsOk);
    }

    [Fact]
    public async Task RecordReconciledNoMatchAsync_AnotherDestinationOfTheSameJob_HasItsOwnRepeatBudgetAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        PublishClaim firstReconcile = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, s_now.AddHours(1));
        Assert.True((await harness.Jobs.RecordReconciledNoMatchAsync(firstReconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None)).IsOk);
        DateTimeOffset later = s_now.AddHours(2);
        ClaimResult claimed = await harness.Jobs.TryClaimAsync(
            new ClaimRequest(job.JobId, PublishEvent.ClaimForPublish, "fake-ig-other", Guid.NewGuid(), later, PublishingTestData.Lease),
            CancellationToken.None);
        PublishClaim otherDestination = Assert.IsType<PublishClaim>(claimed.Claim);
        Assert.True((await harness.Jobs.RecordPublishCallStartedAsync(otherDestination, later.AddSeconds(1), CancellationToken.None)).IsOk);
        await PublishingTestData.RecordUncertainAsync(harness, otherDestination, later);
        PublishClaim secondReconcile = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, s_now.AddHours(3));

        StoreWriteResult result = await harness.Jobs.RecordReconciledNoMatchAsync(secondReconcile, new ReconciledNoMatchWrite(s_now.AddHours(3)), CancellationToken.None);

        Assert.True(result.IsOk);
    }

    [Fact]
    public async Task TryClaimForReconciliationAsync_JobNotUnknown_IsRefusedAndLeaseHeldIsRespectedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);

        ClaimResult scheduled = await harness.Jobs.TryClaimForReconciliationAsync(new ReconciliationClaimRequest(job.JobId, s_now, PublishingTestData.Lease), CancellationToken.None);
        await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        PublishClaim first = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, s_now.AddHours(1));
        ClaimResult concurrent = await harness.Jobs.TryClaimForReconciliationAsync(new ReconciliationClaimRequest(job.JobId, s_now.AddHours(1).AddMinutes(1), PublishingTestData.Lease), CancellationToken.None);

        Assert.Equal(ClaimOutcome.IllegalTransition, scheduled.Outcome);
        Assert.Equal(ClaimOutcome.LeaseHeld, concurrent.Outcome);
        Assert.Equal(2, first.FencingToken);
    }

    [Fact]
    public async Task GetAttemptHistoryAsync_TwoDestinations_ReturnsOnlyTheRequestedDestinationAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim first = await PublishingTestData.ClaimAsync(harness, job.JobId);
        Assert.True((await harness.Jobs.RecordOutcomeAsync(first, new OutcomeWrite(AttemptOutcome.TransientFailure, PublishEvent.PreparationRetry, s_now.AddMinutes(1)), CancellationToken.None)).IsOk);
        ClaimResult second = await harness.Jobs.TryClaimAsync(
            new ClaimRequest(job.JobId, PublishEvent.ClaimForPublish, "fake-ig-other", Guid.NewGuid(), s_now.AddMinutes(2), PublishingTestData.Lease),
            CancellationToken.None);
        Assert.True(second.IsClaimed);

        IReadOnlyList<PublishAttemptRecord> original = await harness.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None);
        IReadOnlyList<PublishAttemptRecord> other = await harness.Jobs.GetAttemptHistoryAsync(job.JobId, "fake-ig-other", CancellationToken.None);

        Assert.Equal(first.AttemptId, Assert.Single(original).AttemptId);
        Assert.Equal(second.Claim!.AttemptId, Assert.Single(other).AttemptId);
        AttemptHistoryScope.EnsureSingleScope(PublishingPlatform.Instagram, original);
    }

    [Fact]
    public async Task ApplyOwnerEventAsync_ResumeHeldJob_SchedulesItAndRejectsAStaleVersionAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval request = PublishingTestData.NewApproval(image, initialStatus: PublishStatus.Held, holdReason: HoldReason.PublishingDisabled);
        Assert.True((await harness.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);
        PublishJobRecord held = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(request.JobId, CancellationToken.None));

        StoreWriteResult stale = await harness.Jobs.ApplyOwnerEventAsync(
            new OwnerStatusChange(held.JobId, PublishEvent.Resume, new StoreVersion(held.Version.Value + 1000), s_now),
            CancellationToken.None);
        StoreWriteResult resumed = await harness.Jobs.ApplyOwnerEventAsync(
            new OwnerStatusChange(held.JobId, PublishEvent.Resume, held.Version, s_now),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Conflict, stale.Status);
        Assert.True(resumed.IsOk);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(held.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.Scheduled, stored.Status);
        Assert.Null(stored.HoldReason);
    }

    [Fact]
    public async Task ApplyOwnerEventAsync_ClaimedEventOrHeldLease_IsRefusedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);

        StoreWriteResult claimedEvent = await harness.Jobs.ApplyOwnerEventAsync(
            new OwnerStatusChange(job.JobId, PublishEvent.PublishStarted, job.Version, s_now),
            CancellationToken.None);
        await PublishingTestData.ClaimAsync(harness, job.JobId);
        PublishJobRecord claimedJob = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        StoreWriteResult whileLeased = await harness.Jobs.ApplyOwnerEventAsync(
            new OwnerStatusChange(job.JobId, PublishEvent.Cancel, claimedJob.Version, s_now.AddMinutes(1)),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Invalid, claimedEvent.Status);
        Assert.Equal(StoreWriteStatus.Conflict, whileLeased.Status);
    }

    [Fact]
    public async Task Writes_FromAWorkerClaimReleasedByAnUncertainOutcome_AreLeaseLostAndCannotReconcileAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim released = await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        PublishAttemptRecord attemptBefore = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, released.AttemptId, CancellationToken.None));
        DateTimeOffset at = s_now.AddMinutes(1);

        StoreWriteResult[] results =
        [
            await harness.Jobs.RecordReconciledNoMatchAsync(released, new ReconciledNoMatchWrite(at), CancellationToken.None),
            await harness.Jobs.CompletePublicationAsync(PublicationCompletion.ForReconciliationMatch(released, at, new RemoteIdWrite(null, "post-1", null), "post-1", at, Guid.NewGuid()), CancellationToken.None),
            await harness.Jobs.RecordRemoteIdsAsync(released, new RemoteIdWrite(null, "post-1", null), CancellationToken.None),
            await harness.Jobs.RecordOutcomeAsync(released, new OutcomeWrite(AttemptOutcome.PlatformRejected, PublishEvent.PermanentFailure, at), CancellationToken.None),
        ];

        Assert.All(results, result => Assert.Equal(StoreWriteStatus.LeaseLost, result.Status));
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(attemptBefore, await harness.Jobs.GetAttemptAsync(job.JobId, released.AttemptId, CancellationToken.None));
    }

    [Fact]
    public async Task RecordReconciledNoMatchAsync_ARemotePostIdIsStored_IsConflictAndTheJobStaysUnknownAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim original = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        Assert.True((await harness.Jobs.RecordRemoteIdsAsync(original, new RemoteIdWrite(null, "post-1", null), CancellationToken.None)).IsOk);
        await PublishingTestData.RecordUncertainAsync(harness, original);
        PublishClaim reconcile = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, s_now.AddHours(1));
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult noMatch = await harness.Jobs.RecordReconciledNoMatchAsync(reconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None);
        PublishJobRecord after = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        StoreWriteResult match = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForReconciliationMatch(reconcile, s_now.AddHours(1), new RemoteIdWrite(null, "post-1", null), "post-1", s_now.AddSeconds(3), Guid.NewGuid()),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Conflict, noMatch.Status);
        Assert.Equal(before, after);
        Assert.True(match.IsOk, match.Message);
    }

    [Fact]
    public async Task TryClaimForReconciliationAsync_ClaimExpiresWithoutAnOutcome_JobStaysUnknownAndIsReclaimableAndTheOldClaimIsLeaseLostAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim original = await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        DateTimeOffset claimedAt = s_now.AddHours(1);
        DateTimeOffset afterExpiry = claimedAt + PublishingTestData.Lease + TimeSpan.FromMinutes(5);
        PublishClaim abandoned = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, claimedAt);
        ClaimResult early = await harness.Jobs.TryClaimForReconciliationAsync(new ReconciliationClaimRequest(job.JobId, claimedAt.AddMinutes(1), PublishingTestData.Lease), CancellationToken.None);

        ClaimResult forPublishing = await harness.Jobs.TryClaimAsync(PublishingTestData.Claim(job.JobId, nowUtc: afterExpiry), CancellationToken.None);
        TakeoverResult takeover = await harness.Jobs.TryTakeOverExpiredLeaseAsync(await BuildTakeoverAsync(harness, job.JobId, afterExpiry), CancellationToken.None);
        PublishJobRecord expired = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        PublishClaim retaken = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, afterExpiry);
        StoreWriteResult late = await harness.Jobs.RecordReconciledNoMatchAsync(abandoned, new ReconciledNoMatchWrite(afterExpiry), CancellationToken.None);

        Assert.Equal(ClaimOutcome.LeaseHeld, early.Outcome);
        Assert.Equal(ClaimOutcome.IllegalTransition, forPublishing.Outcome);
        Assert.False(takeover.IsTakenOver);
        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, expired.Status);
        Assert.Equal(original.AttemptId, expired.CurrentAttemptId);
        Assert.Equal(original.AttemptId, retaken.AttemptId);
        Assert.Equal(abandoned.FencingToken + 1, retaken.FencingToken);
        Assert.Equal(StoreWriteStatus.LeaseLost, late.Status);
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, original.AttemptId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.TimeoutAfterSend, attempt.Outcome);
        Assert.Single(await harness.Jobs.GetAttemptHistoryAsync(job.JobId, PublishingTestData.InstagramDestination, CancellationToken.None));

        // The repeat budget was not consumed: the reconciler that holds the live claim may still record a no-match, and a late write afterwards is lease lost.
        StoreWriteResult noMatch = await harness.Jobs.RecordReconciledNoMatchAsync(retaken, new ReconciledNoMatchWrite(afterExpiry.AddMinutes(1)), CancellationToken.None);
        StoreWriteResult afterRelease = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForReconciliationMatch(retaken, afterExpiry.AddMinutes(2), new RemoteIdWrite(null, "post-1", null), "post-1", s_now.AddSeconds(3), Guid.NewGuid()),
            CancellationToken.None);
        Assert.True(noMatch.IsOk, noMatch.Message);
        Assert.Equal(StoreWriteStatus.LeaseLost, afterRelease.Status);
        Assert.Equal(PublishStatus.Scheduled, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    private static async Task<TakeoverRequest> BuildTakeoverAsync(IPublishingStoreHarness harness, Guid jobId, DateTimeOffset now)
    {
        PublishJobRecord job = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(jobId, CancellationToken.None));
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(jobId, job.CurrentAttemptId!.Value, CancellationToken.None));
        TakeoverDecision decision = AttemptTakeoverPolicy.Decide(attempt, job.LeaseExpiresAtUtc!.Value, now);
        PublishEvent takeoverEvent = AttemptTakeoverPolicy.ToEvent(decision) ?? PublishEvent.LeaseExpiredReRunSafe;
        return new TakeoverRequest(jobId, job.FencingToken, job.CurrentAttemptId.Value, job.Version, takeoverEvent, now);
    }
}
