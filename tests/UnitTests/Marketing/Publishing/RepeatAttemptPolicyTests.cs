using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="RepeatAttemptPolicy"/>: Requirement 17.6, exactly one repeated attempt.</summary>
public sealed class RepeatAttemptPolicyTests
{
    [Fact]
    public void Decide_FirstUnknownAttemptOnly_AllowsOneRepeat()
    {
        PublishAttemptRecord[] attempts = [Attempt(PublishingPlatform.Facebook, 1, AttemptOutcome.TimeoutAfterSend)];

        Assert.Equal(RepeatAttemptDecision.RepeatAllowed, RepeatAttemptPolicy.Decide(PublishingPlatform.Facebook, attempts));
    }

    [Fact]
    public void Decide_EmptyHistory_AllowsOneRepeat()
    {
        Assert.Equal(RepeatAttemptDecision.RepeatAllowed, RepeatAttemptPolicy.Decide(PublishingPlatform.Instagram, []));
    }

    [Fact]
    public void Decide_EarlierAttemptWasReconciledNoMatch_RequiresOwnerResolution()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Instagram, 1, AttemptOutcome.ReconciledNoMatch),
            Attempt(PublishingPlatform.Instagram, 2, AttemptOutcome.OutcomeUnknown),
        ];

        Assert.Equal(RepeatAttemptDecision.OwnerResolutionRequired, RepeatAttemptPolicy.Decide(PublishingPlatform.Instagram, attempts));
    }

    [Fact]
    public void Decide_SecondNoMatchAfterRepeatThatTimedOut_KeepsJobUnknown()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Facebook, 1, AttemptOutcome.ReconciledNoMatch),
            Attempt(PublishingPlatform.Facebook, 2, AttemptOutcome.TimeoutAfterSend),
        ];

        RepeatAttemptDecision decision = RepeatAttemptPolicy.Decide(PublishingPlatform.Facebook, attempts);

        Assert.Equal(RepeatAttemptDecision.OwnerResolutionRequired, decision);
        Assert.Null(RepeatAttemptPolicy.ToEvent(decision));
    }

    [Fact]
    public void Decide_OtherPlatformUsedItsRepeat_DoesNotAffectThisPlatform()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Facebook, 1, AttemptOutcome.ReconciledNoMatch),
            Attempt(PublishingPlatform.Instagram, 1, AttemptOutcome.TimeoutAfterSend),
        ];

        Assert.Equal(RepeatAttemptDecision.RepeatAllowed, RepeatAttemptPolicy.Decide(PublishingPlatform.Instagram, attempts));
        Assert.Equal(RepeatAttemptDecision.OwnerResolutionRequired, RepeatAttemptPolicy.Decide(PublishingPlatform.Facebook, attempts));
    }

    [Fact]
    public void ToEvent_RepeatAllowed_MapsToReconcileNoMatchWhichTheMachineAccepts()
    {
        PublishEvent? publishEvent = RepeatAttemptPolicy.ToEvent(RepeatAttemptDecision.RepeatAllowed);

        Assert.Equal(PublishEvent.ReconcileNoMatch, publishEvent);
        Assert.Equal(
            PublishStatus.Scheduled,
            PublishStatusMachine.Apply(PublishStatus.PublishingOutcomeUnknown, publishEvent!.Value).NewStatus);
    }

    [Fact]
    public void ToEvent_OwnerResolutionRequired_ReturnsNoEvent()
    {
        Assert.Null(RepeatAttemptPolicy.ToEvent(RepeatAttemptDecision.OwnerResolutionRequired));
    }

    [Fact]
    public void ToEvent_UndefinedDecision_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RepeatAttemptPolicy.ToEvent((RepeatAttemptDecision)99));
    }

    [Fact]
    public void Decide_NullAttempts_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => RepeatAttemptPolicy.Decide(PublishingPlatform.Facebook, null!));
    }

    [Fact]
    public void Decide_Values_ArePinned()
    {
        Assert.Equal(0, (int)RepeatAttemptDecision.RepeatAllowed);
        Assert.Equal(1, (int)RepeatAttemptDecision.OwnerResolutionRequired);
    }

    private static PublishAttemptRecord Attempt(PublishingPlatform platform, int number, AttemptOutcome outcome) =>
        PublishRetryPolicyTests.Attempt(platform, number, outcome);
}
