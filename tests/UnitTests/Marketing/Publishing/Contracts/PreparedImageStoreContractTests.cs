using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>
/// The behavior every <see cref="IPreparedImageStore"/> and <see cref="IPreparedImagePurgeStore"/> must have: a verified
/// checksum on save, and a purge that is re-checked against the references when it runs.
/// </summary>
public abstract class PreparedImageStoreContractTests
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;
    private static readonly TimeSpan s_retention = TimeSpan.FromDays(30);

    protected abstract IPublishingStoreHarness CreateHarness();

    [Fact]
    public async Task SaveAsync_ChecksumMismatch_IsRefusedAndNothingIsStoredAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        byte[] bytes = PublishingTestData.ImageBytes(1);
        using var stream = new MemoryStream(bytes);
        Guid imageId = Guid.NewGuid();
        var request = new PreparedImageSaveRequest(imageId, stream, "image/jpeg", 100, 100, Guid.NewGuid(), new string('0', 64), s_now);

        Result<PreparedImageRecord> result = await harness.Images.SaveAsync(request, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Null(await harness.Images.GetAsync(imageId, CancellationToken.None));
    }

    [Fact]
    public async Task SaveAsync_NonJpegType_IsRefusedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        byte[] bytes = PublishingTestData.ImageBytes(1);
        using var stream = new MemoryStream(bytes);
        var request = new PreparedImageSaveRequest(Guid.NewGuid(), stream, "image/png", 100, 100, Guid.NewGuid(), PublishingTestData.Sha256(bytes), s_now);

        Result<PreparedImageRecord> result = await harness.Images.SaveAsync(request, CancellationToken.None);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task OpenReadAsync_StoredImage_ReturnsTheBytesAndTheChecksumMatchesAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness, seed: 3);

        Result<PreparedImageHandle> opened = await harness.Images.OpenReadAsync(image.Id, CancellationToken.None);
        Result<string> checksum = await harness.Images.ComputeSha256Async(image.Id, CancellationToken.None);

        await using PreparedImageHandle handle = opened.Value;
        using var copy = new MemoryStream();
        await handle.Content.CopyToAsync(copy, CancellationToken.None);
        Assert.Equal(PublishingTestData.ImageBytes(3), copy.ToArray());
        Assert.Equal(image.Sha256, checksum.Value);
        Assert.Equal(image.Sha256, handle.Sha256);
    }

    [Fact]
    public async Task TryPurgeAsync_UnreferencedImage_DeletesBytesAndMarksPurgedOnceAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);

        PurgeResult first = await harness.Purge.TryPurgeAsync(new PurgeRequest(image.Id, s_now, s_retention), token => harness.Images.DeleteContentAsync(image.Id, token), CancellationToken.None);
        PurgeResult second = await harness.Purge.TryPurgeAsync(new PurgeRequest(image.Id, s_now.AddDays(1), s_retention), token => harness.Images.DeleteContentAsync(image.Id, token), CancellationToken.None);

        Assert.True(first.IsPurged);
        Assert.Equal(PurgeOutcome.Retained, second.Outcome);
        Assert.Contains(PurgeRetentionReason.AlreadyPurged, second.RetentionReasons);
        PreparedImageRecord stored = Assert.IsType<PreparedImageRecord>(await harness.Images.GetAsync(image.Id, CancellationToken.None));
        Assert.Equal(s_now, stored.PurgedAtUtc);
        Assert.True((await harness.Images.OpenReadAsync(image.Id, CancellationToken.None)).IsFailure);
    }

    [Fact]
    public async Task TryPurgeAsync_ReferenceAppearsBetweenLoadAndPurge_IsRetainedAndBytesAreKeptAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        PurgeInput loaded = Assert.IsType<PurgeInput>(await harness.Purge.LoadPurgeInputAsync(image.Id, CancellationToken.None));
        Assert.True(PreparedImagePurgePolicy.Evaluate(loaded.Image, loaded.References, s_now, s_retention).IsPurgeable);
        Assert.True((await harness.Approvals.ApproveAsync(PublishingTestData.NewApproval(image), CancellationToken.None)).IsApproved);
        bool deleteCalled = false;

        PurgeResult result = await harness.Purge.TryPurgeAsync(
            new PurgeRequest(image.Id, s_now, s_retention),
            token =>
            {
                deleteCalled = true;
                return harness.Images.DeleteContentAsync(image.Id, token);
            },
            CancellationToken.None);

        Assert.Equal(PurgeOutcome.Retained, result.Outcome);
        Assert.Contains(PurgeRetentionReason.ActiveJob, result.RetentionReasons);
        Assert.False(deleteCalled);
        Assert.Null((await harness.Images.GetAsync(image.Id, CancellationToken.None))!.PurgedAtUtc);
        Assert.True((await harness.Images.OpenReadAsync(image.Id, CancellationToken.None)).IsSuccess);
    }

    [Fact]
    public async Task MarkPurgedAsync_ReferenceAppearsBetweenLoadAndMark_IsRetainedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        PurgeInput loaded = Assert.IsType<PurgeInput>(await harness.Purge.LoadPurgeInputAsync(image.Id, CancellationToken.None));
        Assert.True(PreparedImagePurgePolicy.Evaluate(loaded.Image, loaded.References, s_now, s_retention).IsPurgeable);
        Assert.True((await harness.Approvals.ApproveAsync(PublishingTestData.NewApproval(image), CancellationToken.None)).IsApproved);

        PurgeResult result = await harness.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, s_now, s_retention), PurgeMarkMode.PolicyChecked, CancellationToken.None);

        Assert.Equal(PurgeOutcome.Retained, result.Outcome);
        Assert.Null((await harness.Images.GetAsync(image.Id, CancellationToken.None))!.PurgedAtUtc);
    }

    [Fact]
    public async Task MarkPurgedAsync_BytesConfirmedMissingWithReferencesCreatedAfterTheFailedCommit_MarksPurgedAndAuditsAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval inWindow = PublishingTestData.NewApproval(image);
        Assert.True((await harness.Approvals.ApproveAsync(inWindow, CancellationToken.None)).IsApproved);
        var link = new NewDeliveryLink(Guid.NewGuid(), image.Id, inWindow.ApprovalId, DeliveryTokenHash.FromBytes(System.Security.Cryptography.RandomNumberGenerator.GetBytes(DeliveryTokenHash.ByteLength)), s_now, s_now.AddHours(2));
        Assert.True((await harness.Links.CreateAsync(link, CancellationToken.None)).IsSuccess);
        Assert.True((await harness.Images.DeleteContentAsync(image.Id, CancellationToken.None)).IsSuccess);
        Guid auditId = Guid.NewGuid();

        PurgeResult policyChecked = await harness.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, s_now, s_retention, auditId), PurgeMarkMode.PolicyChecked, CancellationToken.None);
        PurgeResult recovered = await harness.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, s_now.AddMinutes(1), s_retention, auditId), PurgeMarkMode.BytesConfirmedMissing, CancellationToken.None);

        Assert.Equal(PurgeOutcome.Retained, policyChecked.Outcome);
        Assert.Equal(PurgeOutcome.Purged, recovered.Outcome);
        Assert.Equal(s_now.AddMinutes(1), (await harness.Images.GetAsync(image.Id, CancellationToken.None))!.PurgedAtUtc);
        PublishAuditEntry entry = Assert.Single(await harness.ListAllAuditEntriesAsync(), candidate => candidate.EventType == PurgeRequest.BytesMissingAuditEventTypeFor(image.Id));
        Assert.Equal(auditId, entry.EntryId);
        Assert.Equal(PublishAuditActorType.System, entry.ActorType);
        Assert.Contains(PurgeRetentionReason.ActiveJob.ToString(), entry.DetailRedacted, StringComparison.Ordinal);
        Assert.Contains(PurgeRetentionReason.DeliveryLinkUnexpired.ToString(), entry.DetailRedacted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApproveAndCreateLink_AfterABytesMissingMark_AreRefusedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval inWindow = PublishingTestData.NewApproval(image);
        Assert.True((await harness.Approvals.ApproveAsync(inWindow, CancellationToken.None)).IsApproved);
        Assert.True((await harness.Images.DeleteContentAsync(image.Id, CancellationToken.None)).IsSuccess);
        Assert.True((await harness.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, s_now, s_retention, Guid.NewGuid()), PurgeMarkMode.BytesConfirmedMissing, CancellationToken.None)).IsPurged);

        ApproveResult approve = await harness.Approvals.ApproveAsync(PublishingTestData.NewApproval(image), CancellationToken.None);
        Result<DeliveryLinkRecord> link = await harness.Links.CreateAsync(
            new NewDeliveryLink(Guid.NewGuid(), image.Id, inWindow.ApprovalId, DeliveryTokenHash.FromBytes(System.Security.Cryptography.RandomNumberGenerator.GetBytes(DeliveryTokenHash.ByteLength)), s_now, s_now.AddHours(2)),
            CancellationToken.None);

        Assert.Equal(ApproveOutcome.PreparedImageUnavailable, approve.Outcome);
        Assert.True(link.IsFailure);
        Assert.True((await harness.Images.OpenReadAsync(image.Id, CancellationToken.None)).IsFailure);
    }

    [Fact]
    public async Task MarkPurgedAsync_BytesConfirmedMissingOnAnAlreadyPurgedImage_IsRetainedWithoutASecondAuditEntryAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        Assert.True((await harness.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, s_now, s_retention, Guid.NewGuid()), PurgeMarkMode.BytesConfirmedMissing, CancellationToken.None)).IsPurged);

        PurgeResult again = await harness.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, s_now.AddMinutes(5), s_retention, Guid.NewGuid()), PurgeMarkMode.BytesConfirmedMissing, CancellationToken.None);

        Assert.Equal(PurgeOutcome.Retained, again.Outcome);
        Assert.Contains(PurgeRetentionReason.AlreadyPurged, again.RetentionReasons);
        Assert.Equal(s_now, (await harness.Images.GetAsync(image.Id, CancellationToken.None))!.PurgedAtUtc);
        Assert.Single(await harness.ListAllAuditEntriesAsync(), candidate => candidate.EventType == PurgeRequest.BytesMissingAuditEventTypeFor(image.Id));
    }

    [Fact]
    public async Task MarkPurgedAsync_BytesConfirmedMissingUnknownImageOrMissingAuditId_IsNotFoundOrRefusedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);

        PurgeResult unknown = await harness.Purge.MarkPurgedAsync(new PurgeRequest(Guid.NewGuid(), s_now, s_retention, Guid.NewGuid()), PurgeMarkMode.BytesConfirmedMissing, CancellationToken.None);
        await Assert.ThrowsAsync<ArgumentException>(() => harness.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, s_now, s_retention), PurgeMarkMode.BytesConfirmedMissing, CancellationToken.None));

        Assert.Equal(PurgeOutcome.NotFound, unknown.Outcome);
        Assert.Null((await harness.Images.GetAsync(image.Id, CancellationToken.None))!.PurgedAtUtc);
    }

    [Fact]
    public async Task TryPurgeAsync_ByteDeleteFails_LeavesTheRecordUnpurgedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);

        PurgeResult result = await harness.Purge.TryPurgeAsync(
            new PurgeRequest(image.Id, s_now, s_retention),
            _ => Task.FromResult(Result.Failure(ErrorCode.Validation, "disk error")),
            CancellationToken.None);

        Assert.Equal(PurgeOutcome.DeleteFailed, result.Outcome);
        Assert.Null((await harness.Images.GetAsync(image.Id, CancellationToken.None))!.PurgedAtUtc);
    }

    [Fact]
    public async Task TryPurgeAsync_ByteDeleteThrows_RollsBackAndPropagatesTheExceptionAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Purge.TryPurgeAsync(
            new PurgeRequest(image.Id, s_now, s_retention),
            _ => throw new InvalidOperationException("disk unavailable"),
            CancellationToken.None));

        Assert.Null((await harness.Images.GetAsync(image.Id, CancellationToken.None))!.PurgedAtUtc);
        PurgeResult retry = await harness.Purge.TryPurgeAsync(
            new PurgeRequest(image.Id, s_now, s_retention),
            token => harness.Images.DeleteContentAsync(image.Id, token),
            CancellationToken.None);
        Assert.Equal(PurgeOutcome.Purged, retry.Outcome);
    }

    [Fact]
    public async Task TryPurgeAsync_ApprovalCommitsWhileTheDeleteCallbackRuns_IsBlockedAndRefusedAfterThePurgeAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        var callbackEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCallback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<PurgeResult> purge = harness.Purge.TryPurgeAsync(
            new PurgeRequest(image.Id, s_now, s_retention),
            async token =>
            {
                callbackEntered.SetResult();
                await releaseCallback.Task;
                return await harness.Images.DeleteContentAsync(image.Id, token);
            },
            CancellationToken.None);
        await callbackEntered.Task;
        Task<ApproveResult> approve = Task.Run(() => harness.Approvals.ApproveAsync(PublishingTestData.NewApproval(image), CancellationToken.None));

        releaseCallback.SetResult();
        PurgeResult purgeResult = await purge;
        ApproveResult approveResult = await approve;

        // The store holds its write lock while the callback runs, so the new reference waits and then finds the image purged.
        Assert.Equal(PurgeOutcome.Purged, purgeResult.Outcome);
        Assert.Equal(ApproveOutcome.PreparedImageUnavailable, approveResult.Outcome);
        Assert.False(approveResult.IsApproved);
    }

    [Fact]
    public async Task ListCandidatesAsync_RetainedImageAheadOfAPurgeableOne_DoesNotStarveItWhenThePagesAreFollowedAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        DateTimeOffset oldest = s_now.AddYears(-10);
        PreparedImageRecord retained = await SaveImageCreatedAtAsync(harness, 11, oldest);
        PreparedImageRecord purgeable = await SaveImageCreatedAtAsync(harness, 12, oldest.AddSeconds(1));
        PreparedImageRecord last = await SaveImageCreatedAtAsync(harness, 13, oldest.AddSeconds(2));
        Assert.True((await harness.Approvals.ApproveAsync(PublishingTestData.NewApproval(retained), CancellationToken.None)).IsApproved);

        IReadOnlyList<Guid> first = await harness.Purge.ListCandidatesAsync(1, null, CancellationToken.None);
        PurgeResult retainedResult = await harness.Purge.TryPurgeAsync(new PurgeRequest(retained.Id, s_now, s_retention), token => harness.Images.DeleteContentAsync(retained.Id, token), CancellationToken.None);
        IReadOnlyList<Guid> again = await harness.Purge.ListCandidatesAsync(1, null, CancellationToken.None);
        IReadOnlyList<Guid> second = await harness.Purge.ListCandidatesAsync(1, first[0], CancellationToken.None);
        PurgeResult purgeableResult = await harness.Purge.TryPurgeAsync(new PurgeRequest(purgeable.Id, s_now, s_retention), token => harness.Images.DeleteContentAsync(purgeable.Id, token), CancellationToken.None);
        IReadOnlyList<Guid> third = await harness.Purge.ListCandidatesAsync(1, second[0], CancellationToken.None);

        Assert.Equal([retained.Id], first);
        Assert.Equal(PurgeOutcome.Retained, retainedResult.Outcome);
        Assert.Equal(first, again);
        Assert.Equal([purgeable.Id], second);
        Assert.Equal(PurgeOutcome.Purged, purgeableResult.Outcome);
        Assert.Equal([last.Id], third);
        Assert.Empty(await harness.Purge.ListCandidatesAsync(1, Guid.NewGuid(), CancellationToken.None));
    }

    private static async Task<PreparedImageRecord> SaveImageCreatedAtAsync(IPublishingStoreHarness harness, int seed, DateTimeOffset createdAtUtc)
    {
        byte[] bytes = PublishingTestData.ImageBytes(seed);
        using var stream = new MemoryStream(bytes);
        var request = new PreparedImageSaveRequest(Guid.NewGuid(), stream, "image/jpeg", 1080, 1350, Guid.NewGuid(), PublishingTestData.Sha256(bytes), createdAtUtc);
        Result<PreparedImageRecord> saved = await harness.Images.SaveAsync(request, CancellationToken.None);
        return saved.Value;
    }

    [Fact]
    public async Task TryPurgeAsync_UnknownImage_ReturnsNotFoundAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();

        PurgeResult result = await harness.Purge.TryPurgeAsync(new PurgeRequest(Guid.NewGuid(), s_now, s_retention), _ => Task.FromResult(Result.Success()), CancellationToken.None);

        Assert.Equal(PurgeOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task TryPurgeAsync_PublishedJobWithinRetention_IsRetainedThenPurgedAfterRetentionWithEvidenceAndIdsKeptAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval request = PublishingTestData.NewApproval(image);
        Assert.True((await harness.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);
        PublishClaim claim = await PublishingTestData.StartPublishingAsync(harness, request.JobId);
        Assert.True((await harness.Jobs.RecordRemoteIdsAsync(claim, new RemoteIdWrite(null, "post-1", "https://example.test/p/1"), CancellationToken.None)).IsOk);
        DateTimeOffset publishedAt = s_now.AddHours(3);
        PublicationCompletion completion = PublicationCompletion.ForWorkerSuccess(claim, publishedAt, null, "post-1", publishedAt, Guid.NewGuid());
        Assert.True((await harness.Jobs.CompletePublicationAsync(completion, CancellationToken.None)).IsOk);

        PurgeResult early = await harness.Purge.TryPurgeAsync(new PurgeRequest(image.Id, publishedAt.AddDays(10), s_retention), token => harness.Images.DeleteContentAsync(image.Id, token), CancellationToken.None);
        PurgeResult late = await harness.Purge.TryPurgeAsync(new PurgeRequest(image.Id, publishedAt.AddDays(31), s_retention), token => harness.Images.DeleteContentAsync(image.Id, token), CancellationToken.None);

        Assert.Contains(PurgeRetentionReason.RetentionNotElapsed, early.RetentionReasons);
        Assert.True(late.IsPurged);
        PublishEvidence evidence = Assert.IsType<PublishEvidence>((await harness.Evidence.GetAsync(request.ApprovalId, CancellationToken.None))!.ToDomainEvidence());
        Assert.Equal(image.Sha256, evidence.ImageSha256);
        PublishJobRecord job = Assert.IsType<PublishJobRecord>(await harness.Jobs.GetJobAsync(request.JobId, CancellationToken.None));
        Assert.Equal("post-1", job.RemotePostId);
        Assert.Equal("https://example.test/p/1", job.RemotePostUrl);
        Assert.Equal("post-1", (await harness.Jobs.GetAttemptAsync(request.JobId, claim.AttemptId, CancellationToken.None))!.RemotePostId);
    }

    [Fact]
    public async Task TryPurgeAsync_UnexpiredDeliveryLink_RetainsAndRevokedLinkDoesNotAsync()
    {
        IPublishingStoreHarness harness = CreateHarness();
        PreparedImageRecord image = await PublishingTestData.SaveImageAsync(harness);
        NewApproval request = PublishingTestData.NewApproval(image);
        Assert.True((await harness.Approvals.ApproveAsync(request, CancellationToken.None)).IsApproved);
        Assert.True((await harness.Approvals.WithdrawAsync(request.ApprovalId, s_now, CancellationToken.None)).IsChanged);
        var link = new NewDeliveryLink(Guid.NewGuid(), image.Id, request.ApprovalId, DeliveryTokenHash.FromBytes(new byte[32]), s_now, s_now.AddHours(2));
        Assert.True((await harness.Links.CreateAsync(link, CancellationToken.None)).IsSuccess);
        DateTimeOffset afterRetention = s_now.AddDays(40);

        PurgeResult withLink = await harness.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, s_now.AddMinutes(30), s_retention), PurgeMarkMode.PolicyChecked, CancellationToken.None);
        Assert.True(await harness.Links.RevokeAsync(link.LinkId, s_now.AddMinutes(31), CancellationToken.None));
        PurgeResult afterRevoke = await harness.Purge.MarkPurgedAsync(new PurgeRequest(image.Id, afterRetention, s_retention), PurgeMarkMode.PolicyChecked, CancellationToken.None);

        Assert.Contains(PurgeRetentionReason.DeliveryLinkUnexpired, withLink.RetentionReasons);
        Assert.True(afterRevoke.IsPurged);
    }
}
