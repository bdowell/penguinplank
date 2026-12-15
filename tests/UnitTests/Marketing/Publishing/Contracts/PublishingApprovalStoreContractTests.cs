using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>
/// The behavior every <see cref="IPublishingApprovalStore"/> and <see cref="IPublishEvidenceStore"/> must have: the
/// approval, its evidence and its job are created together, and an Approved approval always has a job.
/// </summary>
public abstract class PublishingApprovalStoreContractTests
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    protected abstract IPublishingStoreHarness CreateHarness();

    [Fact]
    public async Task ApproveAsync_ValidRequest_CreatesApprovedApprovalWithJobAndEvidenceAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval request = PublishingTestData.NewApproval(image);

        ApproveResult result = await harness.Approvals.ApproveAsync(request, CancellationToken.None);

        Assert.True(result.IsApproved);
        ApprovalRecord approval = Assert.IsType<ApprovalRecord>(result.Approval);
        Assert.Equal(ApprovalState.Approved, approval.State);
        Assert.Equal(request.JobId, approval.JobId);
        PublishJobRecord job = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobByApprovalAsync(request.ApprovalId, CancellationToken.None));
        Assert.Equal(PublishStatus.Scheduled, job.Status);
        Assert.Equal(0, job.FencingToken);
        PublishEvidenceRecord evidence = Assert.IsType<PublishEvidenceRecord>(await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None));
        Assert.Equal(image.Sha256, evidence.ImageSha256);
        Assert.Equal("image/jpeg", evidence.MimeType);
        Assert.Equal(request.Snapshot.ContentHash, evidence.ApprovedContentHash);
        Assert.Null(evidence.RemotePublicationId);
        Assert.Null(evidence.ToDomainEvidence());
    }

    [Fact]
    public async Task ApproveAsync_SecondLiveApprovalForSameDraftAndPlatform_IsRefusedWithoutAnyWriteAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        Guid draftId = Guid.NewGuid();
        NewApproval first = PublishingTestData.NewApproval(image, draftId);
        NewApproval second = PublishingTestData.NewApproval(image, draftId);
        Assert.True((await harness.Approvals.ApproveAsync(first, CancellationToken.None)).IsApproved);

        ApproveResult result = await harness.Approvals.ApproveAsync(second, CancellationToken.None);

        Assert.Equal(ApproveOutcome.LiveApprovalExists, result.Outcome);
        Assert.Null(await harness.Approvals.GetAsync(second.ApprovalId, CancellationToken.None));
        Assert.Null(await harness.Jobs.GetJobAsync(second.JobId, CancellationToken.None));
        Assert.Null(await harness.Evidence.GetAsync(second.ApprovalId, CancellationToken.None));
    }

    [Fact]
    public async Task ApproveAsync_OtherPlatformOfTheSameDraft_IsIndependentAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        Guid draftId = Guid.NewGuid();

        ApproveResult instagram = await harness.Approvals.ApproveAsync(PublishingTestData.NewApproval(image, draftId, PublishingPlatform.Instagram), CancellationToken.None);
        ApproveResult facebook = await harness.Approvals.ApproveAsync(PublishingTestData.NewApproval(image, draftId, PublishingPlatform.Facebook), CancellationToken.None);

        Assert.True(instagram.IsApproved);
        Assert.True(facebook.IsApproved);
        Assert.Equal(2, (await harness.Approvals.ListByDraftAsync(draftId, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task ApproveAsync_AfterWithdraw_AllowsANewApprovalForTheSameDraftAndPlatformAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        Guid draftId = Guid.NewGuid();
        NewApproval first = PublishingTestData.NewApproval(image, draftId);
        Assert.True((await harness.Approvals.ApproveAsync(first, CancellationToken.None)).IsApproved);
        Assert.True((await harness.Approvals.WithdrawAsync(first.ApprovalId, s_now.AddMinutes(1), CancellationToken.None)).IsChanged);

        ApproveResult replacement = await harness.Approvals.ApproveAsync(PublishingTestData.NewApproval(image, draftId), CancellationToken.None);

        Assert.True(replacement.IsApproved);
    }

    [Fact]
    public async Task ApproveAsync_UnknownOrPurgedImage_IsRefusedWithoutAnyWriteAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval unknownImage = PublishingTestData.NewApproval(image with { Id = Guid.NewGuid() });
        Assert.True((await harness.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, s_now, TimeSpan.FromDays(30)), CancellationToken.None)).IsPurged);
        NewApproval purgedImage = PublishingTestData.NewApproval(image);

        ApproveResult unknown = await harness.Approvals.ApproveAsync(unknownImage, CancellationToken.None);
        ApproveResult purged = await harness.Approvals.ApproveAsync(purgedImage, CancellationToken.None);

        Assert.Equal(ApproveOutcome.PreparedImageUnavailable, unknown.Outcome);
        Assert.Equal(ApproveOutcome.PreparedImageUnavailable, purged.Outcome);
        Assert.Null(await harness.Approvals.GetAsync(purgedImage.ApprovalId, CancellationToken.None));
        Assert.Null(await harness.Jobs.GetJobAsync(purgedImage.JobId, CancellationToken.None));
    }

    [Theory]
    [InlineData("width")]
    [InlineData("height")]
    [InlineData("size")]
    public async Task ApproveAsync_EvidenceFactsDifferFromTheStoredImage_IsRefusedWithoutAnyWriteAsync(string differingFact)
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        var wrongSeed = new PublishEvidenceSeed(
            image.Sha256,
            differingFact == "width" ? image.Width + 1 : image.Width,
            differingFact == "height" ? image.Height + 1 : image.Height,
            differingFact == "size" ? image.SizeBytes + 1 : image.SizeBytes,
            image.MimeType);
        NewApproval request = PublishingTestData.NewApproval(image, evidenceSeed: wrongSeed);

        ApproveResult result = await harness.Approvals.ApproveAsync(request, CancellationToken.None);

        Assert.Equal(ApproveOutcome.EvidenceMismatch, result.Outcome);
        Assert.Null(await harness.Approvals.GetAsync(request.ApprovalId, CancellationToken.None));
        Assert.Null(await harness.Jobs.GetJobAsync(request.JobId, CancellationToken.None));
        Assert.Null(await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None));
    }

    [Fact]
    public async Task ApproveAsync_ValidRequest_RecordsEvidenceFactsOfTheStoredImageAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval request = PublishingTestData.NewApproval(image);

        Assert.True((await harness.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);

        PublishEvidenceRecord evidence = Assert.IsType<PublishEvidenceRecord>(await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None));
        Assert.Equal(image.Width, evidence.ImageWidth);
        Assert.Equal(image.Height, evidence.ImageHeight);
        Assert.Equal(image.SizeBytes, evidence.ImageSizeBytes);
        Assert.Equal(image.MimeType, evidence.MimeType);
    }

    [Fact]
    public async Task ApproveAsync_DuplicateApprovalId_IsRefusedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval first = PublishingTestData.NewApproval(image);
        Assert.True((await harness.Approvals.ApproveAsync(first, CancellationToken.None)).IsApproved);
        NewApproval duplicate = PublishingTestData.NewApproval(image, approvalId: first.ApprovalId);

        ApproveResult result = await harness.Approvals.ApproveAsync(duplicate, CancellationToken.None);

        Assert.Equal(ApproveOutcome.DuplicateId, result.Outcome);
        Assert.Equal(first.JobId, (await harness.Jobs.GetJobByApprovalAsync(first.ApprovalId, CancellationToken.None))!.JobId);
    }

    [Fact]
    public async Task ApproveAsync_JobStartsHeld_CreatesTheJobHeldWithItsReasonAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval request = PublishingTestData.NewApproval(image, initialStatus: PublishStatus.Held, holdReason: HoldReason.PublishingDisabled);

        ApproveResult result = await harness.Approvals.ApproveAsync(request, CancellationToken.None);

        Assert.True(result.IsApproved);
        PublishJobRecord job = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(request.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.Held, job.Status);
        Assert.Equal(HoldReason.PublishingDisabled, job.HoldReason);
    }

    [Fact]
    public async Task WithdrawAsync_ScheduledJob_WithdrawsTheApprovalAndCancelsTheJobTogetherAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);

        ApprovalChangeResult result = await harness.Approvals.WithdrawAsync(request.ApprovalId, s_now.AddMinutes(1), CancellationToken.None);

        Assert.True(result.IsChanged);
        Assert.Equal(PublishStatus.Cancelled, result.JobStatus);
        Assert.Equal(ApprovalState.Withdrawn, (await harness.Approvals.GetAsync(request.ApprovalId, CancellationToken.None))!.State);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.Cancelled, stored.Status);
        Assert.Equal(s_now.AddMinutes(1), stored.TerminalAtUtc);
    }

    [Fact]
    public async Task WithdrawAsync_JobBeingPrepared_IsRefusedAndNothingChangesAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);
        await PublishingTestData.ClaimAsync(harness, job.JobId);

        ApprovalChangeResult result = await harness.Approvals.WithdrawAsync(request.ApprovalId, s_now.AddMinutes(1), CancellationToken.None);

        Assert.Equal(ApprovalChangeOutcome.JobNotCancellable, result.Outcome);
        Assert.Equal(ApprovalState.Approved, (await harness.Approvals.GetAsync(request.ApprovalId, CancellationToken.None))!.State);
        Assert.Equal(PublishStatus.Preparing, (await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task InvalidateAsync_ScheduledJob_InvalidatesTheApprovalAndHoldsTheJobTogetherAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, PublishJobRecord job) = await PublishingTestData.CreateJobAsync(harness);

        ApprovalChangeResult result = await harness.Approvals.InvalidateAsync(request.ApprovalId, InvalidationTrigger.CaptionEdited, s_now.AddMinutes(1), CancellationToken.None);

        Assert.True(result.IsChanged);
        ApprovalRecord approval = Assert.IsType<ApprovalRecord>(await harness.Approvals.GetAsync(request.ApprovalId, CancellationToken.None));
        Assert.Equal(ApprovalState.Invalidated, approval.State);
        Assert.Equal(InvalidationTrigger.CaptionEdited, approval.InvalidatedTrigger);
        PublishJobRecord stored = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(job.JobId, CancellationToken.None));
        Assert.Equal(PublishStatus.Held, stored.Status);
        Assert.Equal(HoldReason.ApprovalInvalidated, stored.HoldReason);
        Assert.Null(await harness.Approvals.GetLiveAsync(request.DraftId, request.Snapshot.Content.Platform, CancellationToken.None));
    }

    [Fact]
    public async Task InvalidateAsync_AlreadyWithdrawn_IsNotLiveAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, _) = await PublishingTestData.CreateJobAsync(harness);
        Assert.True((await harness.Approvals.WithdrawAsync(request.ApprovalId, s_now, CancellationToken.None)).IsChanged);

        ApprovalChangeResult result = await harness.Approvals.InvalidateAsync(request.ApprovalId, InvalidationTrigger.PhotosChanged, s_now, CancellationToken.None);

        Assert.Equal(ApprovalChangeOutcome.NotLive, result.Outcome);
    }

    [Fact]
    public async Task RecordPublicationAsync_Twice_IsWriteOnceAndKeepsImageFactsAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        (NewApproval request, _) = await PublishingTestData.CreateJobAsync(harness);
        DateTimeOffset publishedAt = s_now.AddHours(3);

        StoreWriteResult first = await harness.Evidence.RecordPublicationAsync(request.ApprovalId, "post-1", publishedAt, CancellationToken.None);
        StoreWriteResult same = await harness.Evidence.RecordPublicationAsync(request.ApprovalId, "post-1", publishedAt, CancellationToken.None);
        StoreWriteResult different = await harness.Evidence.RecordPublicationAsync(request.ApprovalId, "post-2", publishedAt, CancellationToken.None);
        StoreWriteResult unknown = await harness.Evidence.RecordPublicationAsync(Guid.NewGuid(), "post-1", publishedAt, CancellationToken.None);

        Assert.True(first.IsOk);
        Assert.True(same.IsOk);
        Assert.Equal(StoreWriteStatus.Conflict, different.Status);
        Assert.Equal(StoreWriteStatus.NotFound, unknown.Status);
        PublishEvidence domain = Assert.IsType<PublishEvidence>((await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None))!.ToDomainEvidence());
        Assert.Equal("post-1", domain.RemotePublicationId);
        Assert.Equal(request.Evidence.ImageSha256, domain.ImageSha256);
        Assert.Equal(request.Snapshot.ContentHash, domain.ApprovedContentHash);
    }
}
