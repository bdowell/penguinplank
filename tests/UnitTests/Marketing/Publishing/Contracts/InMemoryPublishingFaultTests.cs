using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Fakes;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>
/// Tests that only the in-memory fakes can run: injected failures between the steps of one composite write must leave
/// no partial state, and the fake database refuses the raw statements a SQL trigger would refuse. The SQL Server
/// equivalents belong to the integration tests of the EF stores.
/// </summary>
public sealed class InMemoryPublishingFaultTests
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    [Theory]
    [InlineData("approval.insertPending")]
    [InlineData("approval.insertJob")]
    [InlineData("approval.insertEvidence")]
    [InlineData("approval.markApproved")]
    public async Task ApproveAsync_FailureAtAnyStep_LeavesNoApprovalJobOrEvidenceAsync(string failingStep)
    {
        var harness = new InMemoryPublishingStoreHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval request = PublishingTestData.NewApproval(image);
        harness.Faults.FailOnStep(failingStep);

        await Assert.ThrowsAsync<InjectedFailureException>(() => harness.Approvals.ApproveAsync(request, CancellationToken.None));

        Assert.Null(await harness.Approvals.GetAsync(request.ApprovalId, CancellationToken.None));
        Assert.Null(await harness.Jobs.GetJobAsync(request.JobId, CancellationToken.None));
        Assert.Null(await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None));
        Assert.Null(await harness.Approvals.GetLiveAsync(request.DraftId, PublishingPlatform.Instagram, CancellationToken.None));
        harness.Faults.Reset();
        Assert.True((await harness.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);
    }

    [Fact]
    public async Task RecordPublishCallStartedAsync_FailureBetweenTheTwoWrites_LeavesNeitherChangeAsync()
    {
        var harness = new InMemoryPublishingStoreHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        harness.Faults.FailOnStep("callStart.job");

        await Assert.ThrowsAsync<InjectedFailureException>(() => harness.Jobs.RecordPublishCallStartedAsync(claim, s_now.AddSeconds(1), CancellationToken.None));

        Assert.Null((await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.PublishCallStartedAtUtc);
        Assert.Equal(PublishStatus.Preparing, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task RecordOutcomeAsync_FailureBetweenTheTwoWrites_LeavesTheAttemptPendingAndTheStatusUnchangedAsync()
    {
        var harness = new InMemoryPublishingStoreHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        harness.Faults.FailOnStep("outcome.job");

        await Assert.ThrowsAsync<InjectedFailureException>(() => harness.Jobs.RecordOutcomeAsync(
            claim,
            new OutcomeWrite(AttemptOutcome.TimeoutAfterSend, PublishEvent.Uncertain, s_now.AddSeconds(30), remoteIds: new RemoteIdWrite(null, "post-1", null)),
            CancellationToken.None));

        Assert.Equal(AttemptOutcome.Pending, (await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.Outcome);
        Assert.Null((await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.RemotePostId);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public async Task RecordReconciledNoMatchAsync_FailureBetweenTheTwoWrites_LeavesNothingChangedAsync()
    {
        var harness = new InMemoryPublishingStoreHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim original = await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        PublishClaim reconcile = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, s_now.AddHours(1));
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        harness.Faults.FailOnStep("noMatch.job");

        await Assert.ThrowsAsync<InjectedFailureException>(() => harness.Jobs.RecordReconciledNoMatchAsync(reconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None));

        Assert.Equal(AttemptOutcome.TimeoutAfterSend, (await harness.Jobs.GetAttemptAsync(job.JobId, original.AttemptId, CancellationToken.None))!.Outcome);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        harness.Faults.Reset();
        Assert.True((await harness.Jobs.RecordReconciledNoMatchAsync(reconcile, new ReconciledNoMatchWrite(s_now.AddHours(1)), CancellationToken.None)).IsOk);
    }

    [Fact]
    public async Task TryTakeOverExpiredLeaseAsync_FailureBetweenTheTwoWrites_LeavesTheLeaseAndAttemptAsTheyWereAsync()
    {
        var harness = new InMemoryPublishingStoreHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        PublishJobRecord read = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        var request = new TakeoverRequest(job.JobId, read.FencingToken, read.CurrentAttemptId!.Value, read.Version, PublishEvent.LeaseExpiredReRunSafe, s_now.AddMinutes(11));
        harness.Faults.FailOnStep("takeover.job");

        await Assert.ThrowsAsync<InjectedFailureException>(() => harness.Jobs.TryTakeOverExpiredLeaseAsync(request, CancellationToken.None));

        Assert.Equal(read, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.Pending, (await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.Outcome);
    }

    [Fact]
    public async Task WithdrawAsync_FailureAfterTheJobWrite_LeavesApprovalAndJobUnchangedAsync()
    {
        var harness = new InMemoryPublishingStoreHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        harness.Faults.FailOnStep("withdraw.approval");

        await Assert.ThrowsAsync<InjectedFailureException>(() => harness.Approvals.WithdrawAsync(request.ApprovalId, s_now, CancellationToken.None));

        Assert.Equal(PublishStatus.Scheduled, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
        Assert.Equal(ApprovalState.Approved, (await harness.Approvals.GetAsync(request.ApprovalId, CancellationToken.None))!.State);
    }

    [Fact]
    public async Task TryPurgeAsync_FailureWhileMarkingPurged_LeavesTheRecordUnpurgedForALaterRetryAsync()
    {
        var harness = new InMemoryPublishingStoreHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        harness.Faults.FailOnStep("image.markPurged");

        await Assert.ThrowsAsync<InjectedFailureException>(() => harness.Purge.TryPurgeAsync(
            new PurgeRequest(image.Id, s_now, TimeSpan.FromDays(30)),
            token => harness.Images.DeleteContentAsync(image.Id, token),
            CancellationToken.None));

        Assert.Null((await harness.Images.GetAsync(image.Id, CancellationToken.None))!.PurgedAtUtc);
        PurgeResult recovery = await harness.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, s_now, TimeSpan.FromDays(30)), PurgeMarkMode.PolicyChecked, CancellationToken.None);
        Assert.True(recovery.IsPurged);
    }

    [Fact]
    public async Task Database_RawDeleteOrReassignOfTheJobOfAnApprovedApproval_IsRefusedAsync()
    {
        var harness = new InMemoryPublishingStoreHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);

        bool deleted = harness.Database.TryDeleteJob(job.JobId);
        bool reassigned = harness.Database.TryReassignJob(job.JobId, Guid.NewGuid());

        Assert.False(deleted);
        Assert.False(reassigned);
        Assert.Equal(request.JobId, (await harness.Jobs.GetJobByApprovalAsync(request.ApprovalId, CancellationToken.None))!.JobId);
    }

    [Fact]
    public async Task Database_RawApprovedStateWithoutJobOrEvidence_IsRefused_AndRawDeletesAreRefusedAsync()
    {
        var harness = new InMemoryPublishingStoreHarness();
        (NewApproval request, _) = await PublishingTestData.CreateJobAsync(harness);
        Assert.True((await harness.Approvals.WithdrawAsync(request.ApprovalId, s_now, CancellationToken.None)).IsChanged);
        Assert.True(harness.Database.TryDeleteJob(Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobByApprovalAsync(request.ApprovalId, CancellationToken.None)).JobId));

        bool approvedWithoutJob = harness.Database.TrySetApprovalState(request.ApprovalId, ApprovalState.Approved);
        bool deleteApproval = harness.Database.TryDeleteApproval(request.ApprovalId);
        bool deleteEvidence = harness.Database.TryDeleteEvidence(request.ApprovalId);

        Assert.False(approvedWithoutJob);
        Assert.False(deleteApproval);
        Assert.False(deleteEvidence);
        Assert.Equal(ApprovalState.Withdrawn, (await harness.Approvals.GetAsync(request.ApprovalId, CancellationToken.None))!.State);
    }

    [Fact]
    public async Task ApprovedApproval_AfterAnySequenceOfStoreOperations_AlwaysHasAJobAndEvidenceAsync()
    {
        var harness = new InMemoryPublishingStoreHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        var requests = new List<NewApproval>();
        for (int i = 0; i < 6; i++)
        {
            NewApproval request = PublishingTestData.NewApproval(image, platform: i % 2 == 0 ? PublishingPlatform.Instagram : PublishingPlatform.Facebook);
            requests.Add(request);
            if (i % 3 != 2)
            {
                harness.Faults.FailOnNthStep((i % 4) + 1);
            }

            try
            {
                await harness.Approvals.ApproveAsync(request, CancellationToken.None);
            }
            catch (InjectedFailureException)
            {
                // Expected: the failure must leave nothing behind.
            }

            harness.Faults.Reset();
        }

        foreach (NewApproval request in requests)
        {
            ApprovalRecord? approval = await harness.Approvals.GetAsync(request.ApprovalId, CancellationToken.None);
            if (approval is { State: ApprovalState.Approved })
            {
                Assert.NotNull(await harness.Jobs.GetJobByApprovalAsync(request.ApprovalId, CancellationToken.None));
                Assert.NotNull(await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None));
            }
            else
            {
                Assert.Null(approval);
                Assert.Null(await harness.Jobs.GetJobAsync(request.JobId, CancellationToken.None));
            }
        }
    }

    [Fact]
    public async Task Stores_CancelledToken_ThrowOperationCanceledAsync()
    {
        var harness = new InMemoryPublishingStoreHarness();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Jobs.TryClaimAsync(PublishingTestData.Claim(Guid.NewGuid()), cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Approvals.GetAsync(Guid.NewGuid(), cancelled.Token));
    }
}
