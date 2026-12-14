using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

public class AttemptTakeoverPolicyTests
{
    private static readonly DateTimeOffset s_expiry = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static PublishAttemptRecord Attempt(
        PublishingPlatform platform,
        DateTimeOffset? publishCallStarted = null,
        DateTimeOffset? outcomeRecorded = null,
        string? containerId = null)
    {
        return new PublishAttemptRecord(
            Guid.NewGuid(),
            Guid.NewGuid(),
            platform,
            "destination-1",
            1,
            1,
            s_expiry.AddMinutes(-5),
            publishCallStarted,
            outcomeRecorded,
            null,
            outcomeRecorded.HasValue ? AttemptOutcome.Succeeded : AttemptOutcome.Pending,
            containerId,
            null);
    }

    [Theory]
    [InlineData(PublishingPlatform.Facebook)]
    [InlineData(PublishingPlatform.Instagram)]
    public void Decide_OneSecondBeforeExpiry_LeaseHeldEvenWithStartedPublishCall(PublishingPlatform platform)
    {
        PublishAttemptRecord started = Attempt(platform, s_expiry.AddMinutes(-1));
        PublishAttemptRecord notStarted = Attempt(platform);

        Assert.Equal(TakeoverDecision.LeaseHeld, AttemptTakeoverPolicy.Decide(started, s_expiry, s_expiry.AddSeconds(-1)));
        Assert.Equal(TakeoverDecision.LeaseHeld, AttemptTakeoverPolicy.Decide(notStarted, s_expiry, s_expiry.AddSeconds(-1)));
    }

    [Theory]
    [InlineData(PublishingPlatform.Facebook)]
    [InlineData(PublishingPlatform.Instagram)]
    public void Decide_ExactlyAtExpiry_LeaseIsExpired(PublishingPlatform platform)
    {
        Assert.Equal(TakeoverDecision.ReRunSafe, AttemptTakeoverPolicy.Decide(Attempt(platform), s_expiry, s_expiry));
        Assert.Equal(
            TakeoverDecision.OutcomeUnknown,
            AttemptTakeoverPolicy.Decide(Attempt(platform, s_expiry.AddMinutes(-1)), s_expiry, s_expiry));
    }

    [Theory]
    [InlineData(PublishingPlatform.Facebook)]
    [InlineData(PublishingPlatform.Instagram)]
    public void Decide_OneSecondAfterExpiry_NoPublishCallStarted_ReRunSafe(PublishingPlatform platform)
    {
        TakeoverDecision decision = AttemptTakeoverPolicy.Decide(Attempt(platform), s_expiry, s_expiry.AddSeconds(1));

        Assert.Equal(TakeoverDecision.ReRunSafe, decision);
    }

    [Theory]
    [InlineData(PublishingPlatform.Facebook)]
    [InlineData(PublishingPlatform.Instagram)]
    public void Decide_PublishCallStartedNoOutcome_OutcomeUnknownWhateverTheWorkerOrRemoteState(PublishingPlatform platform)
    {
        // The decision has no input for "worker still running" or "remote request accepted/outstanding",
        // so the same attempt must give the same answer; this pins that expiry alone never re-publishes.
        PublishAttemptRecord attempt = Attempt(platform, s_expiry.AddMinutes(-2));

        TakeoverDecision first = AttemptTakeoverPolicy.Decide(attempt, s_expiry, s_expiry.AddSeconds(1));
        TakeoverDecision second = AttemptTakeoverPolicy.Decide(attempt, s_expiry, s_expiry.AddHours(6));

        Assert.Equal(TakeoverDecision.OutcomeUnknown, first);
        Assert.Equal(TakeoverDecision.OutcomeUnknown, second);
    }

    [Fact]
    public void Decide_PublishCallStartedWithRecordedOutcome_NeverReRunSafe()
    {
        PublishAttemptRecord attempt = Attempt(
            PublishingPlatform.Facebook, s_expiry.AddMinutes(-2), s_expiry.AddMinutes(-1));

        Assert.Equal(TakeoverDecision.OutcomeUnknown, AttemptTakeoverPolicy.Decide(attempt, s_expiry, s_expiry.AddSeconds(1)));
    }

    [Theory]
    [InlineData(AttemptOutcome.TimeoutAfterSend)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend)]
    [InlineData(AttemptOutcome.OutcomeUnknown)]
    [InlineData(AttemptOutcome.Succeeded)]
    [InlineData((AttemptOutcome)99)]
    public void Decide_RecordedUncertainOutcomeWithoutCallStart_OutcomeUnknownNeverReRunSafe(AttemptOutcome outcome)
    {
        PublishAttemptRecord attempt = Attempt(PublishingPlatform.Facebook) with { Outcome = outcome };

        Assert.Equal(TakeoverDecision.OutcomeUnknown, AttemptTakeoverPolicy.Decide(attempt, s_expiry, s_expiry));
    }

    [Theory]
    [InlineData(PublishingPlatform.Facebook)]
    [InlineData(PublishingPlatform.Instagram)]
    public void Decide_RemotePostIdWithoutCallStart_OutcomeUnknownNeverReRunSafe(PublishingPlatform platform)
    {
        PublishAttemptRecord attempt = Attempt(platform) with { RemotePostId = "post-1" };

        Assert.Equal(TakeoverDecision.OutcomeUnknown, AttemptTakeoverPolicy.Decide(attempt, s_expiry, s_expiry.AddSeconds(1)));
    }

    [Theory]
    [InlineData(AttemptOutcome.Pending)]
    [InlineData(AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.RateLimited)]
    [InlineData(AttemptOutcome.ReconciledNoMatch)]
    public void Decide_DefiniteNoPostOutcomeWithoutCallStart_ReRunSafe(AttemptOutcome outcome)
    {
        PublishAttemptRecord attempt = Attempt(PublishingPlatform.Instagram, containerId: "container-1") with { Outcome = outcome };

        Assert.Equal(TakeoverDecision.ReRunSafe, AttemptTakeoverPolicy.Decide(attempt, s_expiry, s_expiry));
    }

    [Fact]
    public void Decide_InconsistentRecordBeforeExpiry_LeaseHeld()
    {
        PublishAttemptRecord attempt = Attempt(PublishingPlatform.Facebook) with { Outcome = AttemptOutcome.TimeoutAfterSend };

        Assert.Equal(TakeoverDecision.LeaseHeld, AttemptTakeoverPolicy.Decide(attempt, s_expiry, s_expiry.AddSeconds(-1)));
    }

    [Fact]
    public void Decide_InstagramContainerCreationOnlyOutstanding_ReRunSafe()
    {
        PublishAttemptRecord attempt = Attempt(PublishingPlatform.Instagram);

        Assert.Equal(TakeoverDecision.ReRunSafe, AttemptTakeoverPolicy.Decide(attempt, s_expiry, s_expiry.AddSeconds(1)));
        Assert.Null(AttemptTakeoverPolicy.ContainerIdToReuse(attempt));
    }

    [Fact]
    public void ContainerIdToReuse_InstagramContainerIdAlreadyReturned_ReturnsIt()
    {
        PublishAttemptRecord attempt = Attempt(PublishingPlatform.Instagram, containerId: "17900000000000001");

        Assert.Equal(TakeoverDecision.ReRunSafe, AttemptTakeoverPolicy.Decide(attempt, s_expiry, s_expiry.AddSeconds(1)));
        Assert.Equal("17900000000000001", AttemptTakeoverPolicy.ContainerIdToReuse(attempt));
    }

    [Fact]
    public void ContainerIdToReuse_FacebookOrBlankId_ReturnsNull()
    {
        Assert.Null(AttemptTakeoverPolicy.ContainerIdToReuse(Attempt(PublishingPlatform.Facebook, containerId: "x")));
        Assert.Null(AttemptTakeoverPolicy.ContainerIdToReuse(Attempt(PublishingPlatform.Instagram, containerId: "  ")));
    }

    [Fact]
    public void Decide_FacebookAndInstagramAttempts_DecideIndependently()
    {
        PublishAttemptRecord facebookStarted = Attempt(PublishingPlatform.Facebook, s_expiry.AddMinutes(-1));
        PublishAttemptRecord instagramIdle = Attempt(PublishingPlatform.Instagram);
        DateTimeOffset now = s_expiry.AddSeconds(1);

        Assert.Equal(TakeoverDecision.OutcomeUnknown, AttemptTakeoverPolicy.Decide(facebookStarted, s_expiry, now));
        Assert.Equal(TakeoverDecision.ReRunSafe, AttemptTakeoverPolicy.Decide(instagramIdle, s_expiry, now));
    }

    [Fact]
    public void Decide_NullAttempt_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => AttemptTakeoverPolicy.Decide(null!, s_expiry, s_expiry));
    }

    [Theory]
    [InlineData(TakeoverDecision.ReRunSafe, PublishEvent.LeaseExpiredReRunSafe)]
    [InlineData(TakeoverDecision.OutcomeUnknown, PublishEvent.LeaseExpiredOutcomeUnknown)]
    public void ToEvent_ExpiredDecision_MapsToLeaseExpiredEvent(TakeoverDecision decision, PublishEvent expected)
    {
        Assert.Equal(expected, AttemptTakeoverPolicy.ToEvent(decision));
    }

    [Fact]
    public void ToEvent_LeaseHeld_ReturnsNoEvent()
    {
        Assert.Null(AttemptTakeoverPolicy.ToEvent(TakeoverDecision.LeaseHeld));
    }

    [Fact]
    public void ToEvent_UndefinedDecision_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AttemptTakeoverPolicy.ToEvent((TakeoverDecision)99));
    }
}
