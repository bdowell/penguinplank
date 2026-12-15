using System.Globalization;
using System.Security.Cryptography;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Contracts;

/// <summary>Builders and fixed values shared by the publishing store contract tests. Every value is fabricated.</summary>
internal static class PublishingTestData
{
    public const string FacebookDestination = "fake-page-100";
    public const string InstagramDestination = "fake-ig-200";

    public static readonly DateTimeOffset Now = new(2027, 6, 1, 12, 0, 0, TimeSpan.Zero);
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);

    public static string Destination(PublishingPlatform platform) =>
        platform == PublishingPlatform.Facebook ? FacebookDestination : InstagramDestination;

    public static byte[] ImageBytes(int seed) => [.. Enumerable.Range(0, 64).Select(i => (byte)((i * 7) + seed))];

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLower(CultureInfo.InvariantCulture);

    public static async Task<PreparedImageRecord> SaveImageAsync(IPublishingStoreHarness harness, int seed = 1, Guid? imageId = null)
    {
        byte[] bytes = ImageBytes(seed);
        using var stream = new MemoryStream(bytes);
        var request = new PreparedImageSaveRequest(imageId ?? Guid.NewGuid(), stream, "image/jpeg", 1080, 1350, Guid.NewGuid(), Sha256(bytes), Now);
        Result<PreparedImageRecord> saved = await harness.Images.SaveAsync(request, CancellationToken.None);
        return saved.Value;
    }

    public static NewApproval NewApproval(
        PreparedImageRecord image,
        Guid? draftId = null,
        PublishingPlatform platform = PublishingPlatform.Instagram,
        Guid? approvalId = null,
        Guid? jobId = null,
        DateTimeOffset? plannedAtUtc = null,
        PublishStatus initialStatus = PublishStatus.Scheduled,
        HoldReason? holdReason = null,
        PublishEvidenceSeed? evidenceSeed = null)
    {
        DateTimeOffset planned = plannedAtUtc ?? Now.AddHours(2);
        var content = new ApprovalContent(
            platform,
            "Come see us!",
            image.ToRef(),
            planned,
            SocialSourceType.Event,
            Guid.NewGuid(),
            PostIntent.Announcement,
            [],
            ImageRemediation.ForCrop(new CropBox(0, 0, 10, 10), Now));
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint(caption: content.Caption, planned: planned, platform: platform);
        ApprovalSnapshot snapshot = ApprovalSnapshot.Create(content, Now, fingerprint);
        PublishEvidenceSeed evidence = evidenceSeed ?? new PublishEvidenceSeed(image.Sha256, image.Width, image.Height, image.SizeBytes, image.MimeType);
        var schedule = new ApprovalScheduleMetadata(new DateTime(2027, 6, 1, 7, 0, 0, DateTimeKind.Unspecified), "America/Los_Angeles", null);
        return new NewApproval(
            approvalId ?? Guid.NewGuid(),
            jobId ?? Guid.NewGuid(),
            draftId ?? Guid.NewGuid(),
            Guid.NewGuid(),
            snapshot,
            schedule,
            evidence,
            initialStatus,
            holdReason,
            Now);
    }

    /// <summary>Creates an image, approves it and returns the approval request and the created job.</summary>
    public static async Task<(NewApproval Request, PublishJobRecord Job)> CreateJobAsync(
        IPublishingStoreHarness harness,
        PublishingPlatform platform = PublishingPlatform.Instagram,
        int imageSeed = 1)
    {
        PreparedImageRecord image = await SaveImageAsync(harness, imageSeed);
        NewApproval request = NewApproval(image, platform: platform);
        ApproveResult approved = await harness.Approvals.ApproveAsync(request, CancellationToken.None);
        Assert.True(approved.IsApproved);
        PublishJobRecord? job = await harness.Jobs.GetJobAsync(request.JobId, CancellationToken.None);
        return (request, Assert.IsType<PublishJobRecord>(job));
    }

    public static ClaimRequest Claim(
        Guid jobId,
        PublishingPlatform platform = PublishingPlatform.Instagram,
        PublishEvent claimEvent = PublishEvent.ClaimForPublish,
        Guid? attemptId = null,
        DateTimeOffset? nowUtc = null) =>
        new(jobId, claimEvent, Destination(platform), attemptId ?? Guid.NewGuid(), nowUtc ?? Now, Lease);

    /// <summary>Claims a job for publication and returns the claim.</summary>
    public static async Task<PublishClaim> ClaimAsync(IPublishingStoreHarness harness, Guid jobId, PublishingPlatform platform = PublishingPlatform.Instagram, DateTimeOffset? nowUtc = null)
    {
        ClaimResult result = await harness.Jobs.TryClaimAsync(Claim(jobId, platform, nowUtc: nowUtc), CancellationToken.None);
        Assert.True(result.IsClaimed);
        return Assert.IsType<PublishClaim>(result.Claim);
    }

    /// <summary>Claims, records the publish call start and returns the claim. The job is Publishing afterwards.</summary>
    public static async Task<PublishClaim> StartPublishingAsync(IPublishingStoreHarness harness, Guid jobId, PublishingPlatform platform = PublishingPlatform.Instagram, DateTimeOffset? nowUtc = null)
    {
        DateTimeOffset at = nowUtc ?? Now;
        PublishClaim claim = await ClaimAsync(harness, jobId, platform, at);
        StoreWriteResult started = await harness.Jobs.RecordPublishCallStartedAsync(claim, at.AddSeconds(1), CancellationToken.None);
        Assert.True(started.IsOk);
        return claim;
    }

    /// <summary>Records an uncertain outcome so the job becomes <see cref="PublishStatus.PublishingOutcomeUnknown"/>.</summary>
    public static async Task RecordUncertainAsync(IPublishingStoreHarness harness, PublishClaim claim, DateTimeOffset? nowUtc = null)
    {
        var write = new OutcomeWrite(AttemptOutcome.TimeoutAfterSend, PublishEvent.Uncertain, (nowUtc ?? Now).AddSeconds(5));
        StoreWriteResult result = await harness.Jobs.RecordOutcomeAsync(claim, write, CancellationToken.None);
        Assert.True(result.IsOk);
    }

    /// <summary>Runs a Scheduled job to <see cref="PublishStatus.PublishingOutcomeUnknown"/> and returns the claim that did it.</summary>
    public static async Task<PublishClaim> RunToUnknownAsync(IPublishingStoreHarness harness, Guid jobId, PublishingPlatform platform = PublishingPlatform.Instagram, DateTimeOffset? nowUtc = null)
    {
        PublishClaim claim = await StartPublishingAsync(harness, jobId, platform, nowUtc);
        await RecordUncertainAsync(harness, claim, nowUtc);
        return claim;
    }

    /// <summary>Takes a reconciliation claim on an unknown-outcome job.</summary>
    public static async Task<PublishClaim> ReconciliationClaimAsync(IPublishingStoreHarness harness, Guid jobId, DateTimeOffset nowUtc)
    {
        ClaimResult result = await harness.Jobs.TryClaimForReconciliationAsync(new ReconciliationClaimRequest(jobId, nowUtc, Lease), CancellationToken.None);
        Assert.True(result.IsClaimed);
        return Assert.IsType<PublishClaim>(result.Claim);
    }
}
