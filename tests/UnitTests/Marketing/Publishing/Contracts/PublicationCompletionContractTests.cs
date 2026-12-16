using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>
/// Store-agnostic contract of <see cref="IPublishJobStore.CompletePublicationAsync"/>: the three completion paths write the
/// job, attempt, remote identifiers, evidence, audit entry and lease release together, are conditional on the fence
/// (worker paths) or the row version (Owner path), and the URL-only Owner resolution never fabricates an id or a time.
/// </summary>
public abstract class PublicationCompletionContractTests
{
    private const string PostUrl = "https://www.example.test/p/abc123def456";
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    protected abstract IPublishingStoreHarness CreateHarness();

    [Fact]
    public async Task CompletePublicationAsync_WorkerSuccess_WritesEveryPartTogetherAndReleasesTheLeaseAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        DateTimeOffset completedAt = s_now.AddSeconds(30);
        DateTimeOffset publishedAt = s_now.AddSeconds(25);
        var ids = new RemoteIdWrite("container-1", "post-1", PostUrl);

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForWorkerSuccess(claim, completedAt, ids, "post-1", publishedAt, Guid.NewGuid()),
            CancellationToken.None);

        Assert.True(result.IsOk, result.Message);
        Assert.Equal(PublishStatus.Published, result.JobStatus);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.Published, stored.Status);
        Assert.Equal(completedAt, stored.TerminalAtUtc);
        Assert.Null(stored.LeaseExpiresAtUtc);
        Assert.Null(stored.ClaimedAtUtc);
        Assert.Equal(claim.FencingToken, stored.FencingToken);
        Assert.Equal("container-1", stored.RemoteContainerId);
        Assert.Equal("post-1", stored.RemotePostId);
        Assert.Equal(PostUrl, stored.RemotePostUrl);
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.Succeeded, attempt.Outcome);
        Assert.Equal(completedAt, attempt.OutcomeRecordedAtUtc);
        Assert.Equal("post-1", attempt.RemotePostId);
        PublishEvidenceRecord evidence = Assert.IsType<PublishEvidenceRecord>(await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None));
        Assert.Equal("post-1", evidence.RemotePublicationId);
        Assert.Equal(publishedAt, evidence.PublishedAtUtc);
        PublishAuditEntry audit = Assert.Single(await harness.Audit.ListForJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublicationCompletion.WorkerEventType, audit.EventType);
        Assert.Equal(PublishAuditActorType.System, audit.ActorType);
        Assert.Equal(request.ApprovalId, audit.ApprovalId);
    }

    [Fact]
    public async Task CompletePublicationAsync_WorkerSuccessWithoutNewIds_UsesThePublicationIdAsThePostIdAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForWorkerSuccess(claim, s_now.AddSeconds(30), null, "post-7", s_now.AddSeconds(30), Guid.NewGuid()),
            CancellationToken.None);

        Assert.True(result.IsOk, result.Message);
        Assert.Equal("post-7", (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.RemotePostId);
    }

    [Fact]
    public async Task CompletePublicationAsync_StaleOrUninitialisedClaim_IsLeaseLostAndChangesNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim oldClaim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        PublishJobRecord current = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        DateTimeOffset later = s_now.AddMinutes(11);
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, oldClaim.AttemptId, CancellationToken.None));
        PublishEvent takeoverEvent = AttemptTakeoverPolicy.ToEvent(AttemptTakeoverPolicy.Decide(attempt, current.LeaseExpiresAtUtc!.Value, later))!.Value;
        TakeoverResult takeover = await harness.Jobs.TryTakeOverExpiredLeaseAsync(
            new TakeoverRequest(job.JobId, current.FencingToken, current.CurrentAttemptId!.Value, current.Version, takeoverEvent, later),
            CancellationToken.None);
        Assert.True(takeover.IsTakenOver);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        PublishClaim[] unusable =
        [
            oldClaim,
            new PublishClaim(job.JobId, Guid.Empty, 0, s_now),
            new PublishClaim(job.JobId, oldClaim.AttemptId, 0, s_now),
            new PublishClaim(job.JobId, Guid.Empty, oldClaim.FencingToken + 1, s_now),
        ];

        foreach (PublishClaim claim in unusable)
        {
            StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
                PublicationCompletion.ForWorkerSuccess(claim, later, new RemoteIdWrite(null, "post-1", null), "post-1", later, Guid.NewGuid()),
                CancellationToken.None);
            Assert.Equal(StoreWriteStatus.LeaseLost, result.Status);
        }

        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Null((await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None))!.RemotePublicationId);
        Assert.Empty(await harness.Audit.ListForJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public async Task CompletePublicationAsync_AttemptThatNeverSentACall_IsInvalidAndChangesNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.ClaimAsync(harness, job.JobId);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForWorkerSuccess(claim, s_now.AddSeconds(5), null, "post-1", s_now.AddSeconds(5), Guid.NewGuid()),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Invalid, result.Status);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Null((await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None))!.RemotePublicationId);
    }

    [Fact]
    public async Task CompletePublicationAsync_CalledTwice_SecondIsRefusedAndNothingIsDuplicatedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        PublicationCompletion first = PublicationCompletion.ForWorkerSuccess(claim, s_now.AddSeconds(30), null, "post-1", s_now.AddSeconds(30), Guid.NewGuid());
        PublicationCompletion second = PublicationCompletion.ForWorkerSuccess(claim, s_now.AddSeconds(40), null, "post-1", s_now.AddSeconds(30), Guid.NewGuid());

        StoreWriteResult one = await harness.Jobs.CompletePublicationAsync(first, CancellationToken.None);
        StoreWriteResult two = await harness.Jobs.CompletePublicationAsync(second, CancellationToken.None);

        Assert.True(one.IsOk);
        Assert.False(two.IsOk);
        Assert.Single(await harness.Audit.ListForJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(s_now.AddSeconds(30), (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.TerminalAtUtc);
    }

    [Fact]
    public async Task CompletePublicationAsync_PublicationIdDiffersFromTheStoredPostId_IsConflictAndChangesNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        Assert.True((await harness.Jobs.RecordRemoteIdsAsync(claim, new RemoteIdWrite(null, "post-1", null), CancellationToken.None)).IsOk);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForWorkerSuccess(claim, s_now.AddSeconds(30), null, "post-2", s_now.AddSeconds(30), Guid.NewGuid()),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Conflict, result.Status);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Null((await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None))!.RemotePublicationId);
        Assert.Equal(AttemptOutcome.Pending, (await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.Outcome);
    }

    [Fact]
    public async Task CompletePublicationAsync_AuditEntryIdAlreadyUsed_IsConflictAndRollsBackEverythingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        var usedId = Guid.NewGuid();
        Assert.True((await harness.Audit.AppendAsync(new PublishAuditEntry(usedId, s_now, PublishAuditActorType.System, null, "Other", request.ApprovalId, job.JobId, "x"), CancellationToken.None)).IsSuccess);
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForWorkerSuccess(claim, s_now.AddSeconds(30), null, "post-1", s_now.AddSeconds(30), usedId),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Conflict, result.Status);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Null((await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None))!.RemotePublicationId);
        Assert.Equal(AttemptOutcome.Pending, (await harness.Jobs.GetAttemptAsync(job.JobId, claim.AttemptId, CancellationToken.None))!.Outcome);
    }

    [Fact]
    public async Task CompletePublicationAsync_ReconciliationMatch_ResolvesTheUncertainAttemptOnceAndUsesTheRemoteTimeAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim original = await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        DateTimeOffset reconciledAt = s_now.AddHours(1);
        PublishClaim reconcile = await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, reconciledAt);
        DateTimeOffset remoteTime = s_now.AddSeconds(3);

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForReconciliationMatch(reconcile, reconciledAt, new RemoteIdWrite(null, "post-9", PostUrl), "post-9", remoteTime, Guid.NewGuid()),
            CancellationToken.None);

        Assert.True(result.IsOk, result.Message);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.Published, stored.Status);
        Assert.Equal(reconcile.FencingToken, stored.FencingToken);
        Assert.Equal(reconciledAt, stored.TerminalAtUtc);
        Assert.Equal("post-9", stored.RemotePostId);
        Assert.Null(stored.LeaseExpiresAtUtc);
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, original.AttemptId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.Succeeded, attempt.Outcome);
        Assert.Equal(reconciledAt, attempt.OutcomeRecordedAtUtc);
        PublishEvidenceRecord evidence = Assert.IsType<PublishEvidenceRecord>(await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None));
        Assert.Equal("post-9", evidence.RemotePublicationId);
        Assert.Equal(remoteTime, evidence.PublishedAtUtc);
        Assert.Equal(PublicationCompletion.ReconciliationEventType, Assert.Single(await harness.Audit.ListForJobAsync(job.JobId, CancellationToken.None)).EventType);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public async Task CompletePublicationAsync_OwnerConfirmed_MapsTheOwnersFactsToTheColumnsWithoutInventingAnythingAsync(bool withUrl, bool withId, bool withRemoteTime)
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim original = await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        PublishJobRecord unknown = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        DateTimeOffset confirmedAt = s_now.AddHours(5);
        DateTimeOffset remoteTime = s_now.AddSeconds(3);
        var ownerId = Guid.NewGuid();

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForOwnerConfirmed(
                job.JobId,
                unknown.Version,
                confirmedAt,
                ownerId,
                Guid.NewGuid(),
                withUrl ? PostUrl : null,
                withId ? "post-5" : null,
                withRemoteTime ? remoteTime : null),
            CancellationToken.None);

        Assert.True(result.IsOk, result.Message);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.Published, stored.Status);
        Assert.Equal(confirmedAt, stored.TerminalAtUtc);
        Assert.Equal(withUrl ? PostUrl : null, stored.RemotePostUrl);
        Assert.Equal(withId ? "post-5" : null, stored.RemotePostId);
        Assert.Equal(original.FencingToken + 1, stored.FencingToken);
        Assert.Null(stored.LeaseExpiresAtUtc);
        PublishEvidenceRecord evidence = Assert.IsType<PublishEvidenceRecord>(await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None));
        Assert.Equal(withRemoteTime ? "post-5" : null, evidence.RemotePublicationId);
        Assert.Equal(withRemoteTime ? remoteTime : null, evidence.PublishedAtUtc);
        PublishAttemptRecord attempt = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, original.AttemptId, CancellationToken.None));
        Assert.Equal(AttemptOutcome.Succeeded, attempt.Outcome);
        PublishAuditEntry audit = Assert.Single(await harness.Audit.ListForJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublicationCompletion.OwnerEventType, audit.EventType);
        Assert.Equal(PublishAuditActorType.Owner, audit.ActorType);
        Assert.Equal(ownerId, audit.ActorId);
        Assert.Contains(withId ? "remote id provided" : "URL only, no remote id", audit.DetailRedacted, StringComparison.Ordinal);
        Assert.Contains(confirmedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture), audit.DetailRedacted, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123def456", audit.DetailRedacted, StringComparison.Ordinal);
        if (withUrl)
        {
            Assert.Contains("https://www.example.test", audit.DetailRedacted, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CompletePublicationAsync_OwnerConfirmedWithNothingToReference_IsInvalidAndChangesNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        PublishJobRecord unknown = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForOwnerConfirmed(job.JobId, unknown.Version, s_now.AddHours(5), Guid.NewGuid(), Guid.NewGuid(), null, null),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Invalid, result.Status);
        Assert.Equal(unknown, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public void ForOwnerConfirmed_RemoteTimeWithoutARemoteId_IsRefusedBecauseTheEvidencePairNeedsBoth()
    {
        Assert.Throws<ArgumentException>(() => PublicationCompletion.ForOwnerConfirmed(
            Guid.NewGuid(),
            new StoreVersion(1),
            s_now,
            Guid.NewGuid(),
            Guid.NewGuid(),
            PostUrl,
            null,
            s_now));
    }

    [Fact]
    public async Task CompletePublicationAsync_OwnerConfirmedWithAStaleVersion_IsConflictAndChangesNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        PublishJobRecord unknown = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForOwnerConfirmed(job.JobId, new StoreVersion(unknown.Version.Value + 1000), s_now.AddHours(5), Guid.NewGuid(), Guid.NewGuid(), PostUrl, null),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Conflict, result.Status);
        Assert.Equal(unknown, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Empty(await harness.Audit.ListForJobAsync(job.JobId, CancellationToken.None));
        Assert.Null((await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None))!.RemotePublicationId);
    }

    [Fact]
    public async Task CompletePublicationAsync_OwnerConfirmedWhileALeaseIsHeld_IsConflictAndChangesNothingAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        DateTimeOffset reconcileAt = s_now.AddHours(1);
        await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, reconcileAt);
        PublishJobRecord leased = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForOwnerConfirmed(job.JobId, leased.Version, reconcileAt.AddMinutes(1), Guid.NewGuid(), Guid.NewGuid(), PostUrl, null),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Conflict, result.Status);
        Assert.Equal(leased, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public async Task CompletePublicationAsync_OwnerConfirmedForAJobThatIsNotUnknown_IsAnIllegalTransitionAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForOwnerConfirmed(job.JobId, job.Version, s_now, Guid.NewGuid(), Guid.NewGuid(), PostUrl, null),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.IllegalTransition, result.Status);
        Assert.Equal(job, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public async Task CompletePublicationAsync_OwnerConfirmed_FencesTheWorkerThatHeldTheOlderClaimAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (_, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim original = await PublishingTestData.RunToUnknownAsync(harness, job.JobId);
        PublishJobRecord unknown = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.True((await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForOwnerConfirmed(job.JobId, unknown.Version, s_now.AddHours(5), Guid.NewGuid(), Guid.NewGuid(), PostUrl, null),
            CancellationToken.None)).IsOk);

        StoreWriteResult staleIds = await harness.Jobs.RecordRemoteIdsAsync(original, new RemoteIdWrite("container-9", null, null), CancellationToken.None);
        StoreWriteResult staleCompletion = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForWorkerSuccess(original, s_now.AddHours(6), null, "post-1", s_now.AddHours(6), Guid.NewGuid()),
            CancellationToken.None);

        Assert.Equal(StoreWriteStatus.LeaseLost, staleIds.Status);
        Assert.Equal(StoreWriteStatus.LeaseLost, staleCompletion.Status);
        Assert.Single(await harness.Audit.ListForJobAsync(job.JobId, CancellationToken.None));
    }

    [Theory]
    [InlineData("owner", "postId")]
    [InlineData("owner", "postUrl")]
    [InlineData("reconciliation", "postId")]
    [InlineData("reconciliation", "postUrl")]
    public async Task CompletePublicationAsync_RemoteValueContradictsAStoredIdentifier_IsConflictAndChangesNothingAsync(string path, string field)
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim original = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        Assert.True((await harness.Jobs.RecordRemoteIdsAsync(original, new RemoteIdWrite(null, "post-1", PostUrl), CancellationToken.None)).IsOk);
        await PublishingTestData.RecordUncertainAsync(harness, original);
        PublishJobRecord unknown = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        DateTimeOffset at = s_now.AddHours(1);
        string otherId = field == "postId" ? "post-2" : "post-1";
        string? otherUrl = field == "postUrl" ? "https://www.example.test/p/other" : null;
        PublicationCompletion completion = path == "owner"
            ? PublicationCompletion.ForOwnerConfirmed(job.JobId, unknown.Version, at, Guid.NewGuid(), Guid.NewGuid(), otherUrl, field == "postId" ? otherId : null)
            : PublicationCompletion.ForReconciliationMatch(
                await PublishingTestData.ReconciliationClaimAsync(harness, job.JobId, at),
                at,
                new RemoteIdWrite(null, otherId, otherUrl),
                otherId,
                s_now.AddSeconds(3),
                Guid.NewGuid());
        PublishJobRecord before = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        PublishAttemptRecord attemptBefore = Assert.IsType<PublishAttemptRecord>(await harness.Jobs.GetAttemptAsync(job.JobId, original.AttemptId, CancellationToken.None));

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(completion, CancellationToken.None);

        Assert.Equal(StoreWriteStatus.Conflict, result.Status);
        Assert.Equal(before, await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(attemptBefore, await harness.Jobs.GetAttemptAsync(job.JobId, original.AttemptId, CancellationToken.None));
        Assert.Null((await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None))!.RemotePublicationId);
        Assert.Empty(await harness.Audit.ListForJobAsync(job.JobId, CancellationToken.None));
    }

    [Fact]
    public async Task CompletePublicationAsync_OwnerConfirmedWithTheStoredIdentifiers_CompletesAsAnIdempotentAgreementAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        PublishClaim original = await PublishingTestData.StartPublishingAsync(harness, job.JobId);
        Assert.True((await harness.Jobs.RecordRemoteIdsAsync(original, new RemoteIdWrite(null, "post-1", PostUrl), CancellationToken.None)).IsOk);
        await PublishingTestData.RecordUncertainAsync(harness, original);
        PublishJobRecord unknown = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        DateTimeOffset remoteTime = s_now.AddSeconds(3);

        StoreWriteResult result = await harness.Jobs.CompletePublicationAsync(
            PublicationCompletion.ForOwnerConfirmed(job.JobId, unknown.Version, s_now.AddHours(1), Guid.NewGuid(), Guid.NewGuid(), PostUrl, "post-1", remoteTime),
            CancellationToken.None);

        Assert.True(result.IsOk, result.Message);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal("post-1", stored.RemotePostId);
        Assert.Equal(PostUrl, stored.RemotePostUrl);
        Assert.Equal("post-1", (await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None))!.RemotePublicationId);
    }
}
