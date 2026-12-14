using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="PreparedImagePurgePolicy"/> and <see cref="PublishEvidence"/>.</summary>
public sealed class PreparedImagePurgePolicyTests
{
    private static readonly TimeSpan s_retention = TimeSpan.FromDays(30);
    private static readonly TimeSpan s_second = TimeSpan.FromSeconds(1);
    private static readonly DateTimeOffset s_terminalAt = new(2027, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_now = s_terminalAt + s_retention + TimeSpan.FromDays(1);
    private static readonly PreparedImageFacts s_image = new(Guid.Parse("11111111-1111-1111-1111-111111111111"), null);
    private static readonly string s_hash = new('a', 64);

    private static PreparedImagePurgeResult Evaluate(params ImageReference[] references)
    {
        return PreparedImagePurgePolicy.Evaluate(s_image, references, s_now, s_retention);
    }

    private static ImageReference Terminal(PublishStatus status = PublishStatus.Published)
    {
        return ImageReference.ForJob(status, s_terminalAt);
    }

    [Fact]
    public void Evaluate_NoReferences_IsPurgeable()
    {
        PreparedImagePurgeResult result = Evaluate();

        Assert.True(result.IsPurgeable);
        Assert.Empty(result.Reasons);
    }

    [Theory]
    [InlineData(PublishStatus.Published)]
    [InlineData(PublishStatus.Cancelled)]
    public void Evaluate_TerminalJobBeyondRetention_IsPurgeable(PublishStatus status)
    {
        Assert.True(Evaluate(Terminal(status)).IsPurgeable);
    }

    [Fact]
    public void Evaluate_AlreadyPurged_IsRetainedAsAlreadyPurged()
    {
        PreparedImageFacts purged = new(s_image.Id, s_now - TimeSpan.FromDays(1));

        PreparedImagePurgeResult result = PreparedImagePurgePolicy.Evaluate(purged, [], s_now, s_retention);

        Assert.Equal([PurgeRetentionReason.AlreadyPurged], result.Reasons);
    }

    [Fact]
    public void Evaluate_FailedJob_IsRetainedAsNotTerminal()
    {
        PreparedImagePurgeResult result = Evaluate(ImageReference.ForJob(PublishStatus.Failed, s_terminalAt));

        Assert.Equal([PurgeRetentionReason.JobNotTerminal], result.Reasons);
    }

    [Fact]
    public void Evaluate_OutcomeUnknownJob_IsRetainedAsNotTerminalAndUnknown()
    {
        PreparedImagePurgeResult result = Evaluate(ImageReference.ForJob(PublishStatus.PublishingOutcomeUnknown));

        Assert.Equal([PurgeRetentionReason.JobNotTerminal, PurgeRetentionReason.JobOutcomeUnknown], result.Reasons);
    }

    [Theory]
    [InlineData(PublishStatus.Scheduled)]
    [InlineData(PublishStatus.Held)]
    [InlineData(PublishStatus.Preparing)]
    [InlineData(PublishStatus.Publishing)]
    public void Evaluate_ActiveJob_IsRetainedAsNotTerminalAndActive(PublishStatus status)
    {
        PreparedImagePurgeResult result = Evaluate(ImageReference.ForJob(status));

        Assert.Equal([PurgeRetentionReason.JobNotTerminal, PurgeRetentionReason.ActiveJob], result.Reasons);
    }

    [Fact]
    public void Evaluate_ActiveRetry_IsRetained()
    {
        PreparedImagePurgeResult result = Evaluate(ImageReference.ForActiveRetry());

        Assert.Equal([PurgeRetentionReason.JobNotTerminal, PurgeRetentionReason.ActiveRetry], result.Reasons);
    }

    [Fact]
    public void Evaluate_PendingApproval_IsRetained()
    {
        PreparedImagePurgeResult result = Evaluate(ImageReference.ForApproval(ApprovalState.Pending));

        Assert.Equal([PurgeRetentionReason.ApprovalPending], result.Reasons);
    }

    [Theory]
    [InlineData(ApprovalState.Approved)]
    [InlineData(ApprovalState.Invalidated)]
    [InlineData(ApprovalState.Withdrawn)]
    public void Evaluate_NonPendingApprovalAlone_IsPurgeable(ApprovalState state)
    {
        Assert.True(Evaluate(ImageReference.ForApproval(state)).IsPurgeable);
    }

    [Fact]
    public void Evaluate_UnexpiredDeliveryLink_IsRetained()
    {
        PreparedImagePurgeResult result = Evaluate(ImageReference.ForDeliveryLink(s_now + s_second));

        Assert.Equal([PurgeRetentionReason.DeliveryLinkUnexpired], result.Reasons);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Evaluate_DeliveryLinkExpiredAtOrBeforeNow_IsPurgeable(int offsetSeconds)
    {
        Assert.True(Evaluate(ImageReference.ForDeliveryLink(s_now + (s_second * offsetSeconds))).IsPurgeable);
    }

    [Fact]
    public void Evaluate_OtherDependency_IsRetained()
    {
        PreparedImagePurgeResult result = Evaluate(ImageReference.ForOtherDependency());

        Assert.Equal([PurgeRetentionReason.OtherDependency], result.Reasons);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void Evaluate_AroundRetentionBoundary_PurgesFromBoundaryInclusive(int offsetSeconds, bool expectedPurgeable)
    {
        DateTimeOffset now = s_terminalAt + s_retention + (s_second * offsetSeconds);

        PreparedImagePurgeResult result = PreparedImagePurgePolicy.Evaluate(s_image, [Terminal()], now, s_retention);

        Assert.Equal(expectedPurgeable, result.IsPurgeable);
        if (!expectedPurgeable)
        {
            Assert.Equal([PurgeRetentionReason.RetentionNotElapsed], result.Reasons);
        }
    }

    [Fact]
    public void Evaluate_ZeroRetentionAtTerminalTime_IsPurgeable()
    {
        PreparedImagePurgeResult result = PreparedImagePurgePolicy.Evaluate(s_image, [Terminal()], s_terminalAt, TimeSpan.Zero);

        Assert.True(result.IsPurgeable);
    }

    [Fact]
    public void Evaluate_TerminalJobWithoutTerminalTime_IsRetained()
    {
        PreparedImagePurgeResult result = Evaluate(ImageReference.ForJob(PublishStatus.Published));

        Assert.Equal([PurgeRetentionReason.RetentionNotElapsed], result.Reasons);
    }

    [Fact]
    public void Evaluate_LatestTerminalJobWithinRetention_IsRetained()
    {
        ImageReference recent = ImageReference.ForJob(PublishStatus.Cancelled, s_now - s_second);

        PreparedImagePurgeResult result = Evaluate(Terminal(), recent);

        Assert.Equal([PurgeRetentionReason.RetentionNotElapsed], result.Reasons);
    }

    [Fact]
    public void Evaluate_MixedReferencesWithOneBlocking_IsRetainedForThatReasonOnly()
    {
        PreparedImagePurgeResult result = Evaluate(
            Terminal(),
            ImageReference.ForApproval(ApprovalState.Approved),
            ImageReference.ForDeliveryLink(s_now - s_second),
            ImageReference.ForJob(PublishStatus.Failed));

        Assert.Equal([PurgeRetentionReason.JobNotTerminal], result.Reasons);
    }

    [Fact]
    public void Evaluate_SeveralBlockingReferences_NamesEveryReasonOnce()
    {
        PreparedImagePurgeResult result = PreparedImagePurgePolicy.Evaluate(
            new PreparedImageFacts(s_image.Id, s_now),
            [
                ImageReference.ForApproval(ApprovalState.Pending),
                ImageReference.ForJob(PublishStatus.Failed),
                ImageReference.ForJob(PublishStatus.Failed),
                ImageReference.ForDeliveryLink(s_now + s_second),
                ImageReference.ForOtherDependency(),
                ImageReference.ForJob(PublishStatus.Published, s_now),
            ],
            s_now,
            s_retention);

        Assert.Equal(
            [
                PurgeRetentionReason.AlreadyPurged,
                PurgeRetentionReason.JobNotTerminal,
                PurgeRetentionReason.RetentionNotElapsed,
                PurgeRetentionReason.ApprovalPending,
                PurgeRetentionReason.DeliveryLinkUnexpired,
                PurgeRetentionReason.OtherDependency,
            ],
            result.Reasons);
    }

    [Fact]
    public void Evaluate_NegativeRetention_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => PreparedImagePurgePolicy.Evaluate(s_image, [], s_now, -s_second));
    }

    [Fact]
    public void Constructor_ValidValues_StoresValuesAndNormalizesHashes()
    {
        Guid approvalId = Guid.NewGuid();
        DateTimeOffset publishedAt = new(2027, 6, 1, 12, 0, 0, TimeSpan.Zero);

        PublishEvidence evidence = new(approvalId, PublishingPlatform.Instagram, "17900000", new string('A', 64), 1080, 1350, 250_000, new string('B', 64), publishedAt);

        Assert.Equal(approvalId, evidence.ApprovalId);
        Assert.Equal(PublishingPlatform.Instagram, evidence.Platform);
        Assert.Equal("17900000", evidence.RemotePublicationId);
        Assert.Equal(new string('a', 64), evidence.ImageSha256);
        Assert.Equal(new string('b', 64), evidence.ApprovedContentHash);
        Assert.Equal((1080, 1350, 250_000L), (evidence.ImageWidth, evidence.ImageHeight, evidence.ImageSizeBytes));
        Assert.Equal(publishedAt, evidence.PublishedAtUtc);
    }

    [Fact]
    public void Constructor_NonUtcPublishedAt_Throws()
    {
        Assert.Throws<ArgumentException>(() => new PublishEvidence(
            Guid.NewGuid(), PublishingPlatform.Facebook, "1_2", s_hash, 10, 10, 10, s_hash, new DateTimeOffset(2027, 6, 1, 12, 0, 0, TimeSpan.FromHours(2))));
    }

    [Fact]
    public void Constructor_BadValues_Throw()
    {
        DateTimeOffset at = s_terminalAt;
        Assert.Throws<ArgumentException>(() => new PublishEvidence(Guid.Empty, PublishingPlatform.Facebook, "1_2", s_hash, 10, 10, 10, s_hash, at));
        Assert.Throws<ArgumentException>(() => new PublishEvidence(Guid.NewGuid(), PublishingPlatform.Facebook, " ", s_hash, 10, 10, 10, s_hash, at));
        Assert.Throws<ArgumentException>(() => new PublishEvidence(Guid.NewGuid(), PublishingPlatform.Facebook, "1_2", "short", 10, 10, 10, s_hash, at));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PublishEvidence(Guid.NewGuid(), PublishingPlatform.Facebook, "1_2", s_hash, 0, 10, 10, s_hash, at));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PublishEvidence(Guid.NewGuid(), (PublishingPlatform)99, "1_2", s_hash, 10, 10, 10, s_hash, at));
    }

    [Fact]
    public void PublishEvidence_Shape_HasNoPreparedImageReference()
    {
        var properties = typeof(PublishEvidence).GetProperties();

        Assert.DoesNotContain(properties, p => p.PropertyType == typeof(PreparedImageRef) || p.PropertyType == typeof(PreparedImageFacts));
        Assert.DoesNotContain(properties, p => p.Name.Contains("PreparedImage", StringComparison.Ordinal));
    }
}
