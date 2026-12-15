using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

public sealed class OutcomeEventPairingTests
{
    private static readonly AttemptOutcome[] s_refusals = [AttemptOutcome.TransientFailure, AttemptOutcome.RateLimited];
    private static readonly AttemptOutcome[] s_rejections = [AttemptOutcome.PlatformRejected, AttemptOutcome.InvalidToken];
    private static readonly AttemptOutcome[] s_uncertain = [AttemptOutcome.TimeoutAfterSend, AttemptOutcome.ConnectionLostAfterSend, AttemptOutcome.OutcomeUnknown];

    public static TheoryData<AttemptOutcome, PublishEvent, bool, bool> AllCombinations()
    {
        var cases = new TheoryData<AttemptOutcome, PublishEvent, bool, bool>();
        foreach (AttemptOutcome outcome in Enum.GetValues<AttemptOutcome>())
        {
            foreach (PublishEvent publishEvent in Enum.GetValues<PublishEvent>())
            {
                foreach (bool callStarted in new[] { false, true })
                {
                    foreach (bool hasPostId in new[] { false, true })
                    {
                        cases.Add(outcome, publishEvent, callStarted, hasPostId);
                    }
                }
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(AllCombinations))]
    public void IsAllowed_EveryOutcomeEventAndAttemptState_MatchesTheDocumentedPairs(AttemptOutcome outcome, PublishEvent publishEvent, bool callStarted, bool hasPostId)
    {
        bool expected = ExpectedAllowed(outcome, publishEvent, callStarted, hasPostId);

        bool actual = OutcomeEventPairing.IsAllowed(outcome, publishEvent, callStarted, hasPostId);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(AttemptOutcome.TimeoutAfterSend)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend)]
    [InlineData(AttemptOutcome.OutcomeUnknown)]
    public void IsAllowed_UncertainOutcome_AllowsOnlyUncertainAndOnlyAfterASentCall(AttemptOutcome outcome)
    {
        foreach (PublishEvent publishEvent in Enum.GetValues<PublishEvent>())
        {
            Assert.Equal(publishEvent == PublishEvent.Uncertain, OutcomeEventPairing.IsAllowed(outcome, publishEvent, publishCallStarted: true, hasRemotePostId: false));
            Assert.False(OutcomeEventPairing.IsAllowed(outcome, publishEvent, publishCallStarted: false, hasRemotePostId: false));
        }
    }

    [Theory]
    [InlineData(AttemptOutcome.Pending)]
    [InlineData(AttemptOutcome.ReconciledNoMatch)]
    public void IsAllowed_PendingOrReconciledNoMatch_IsNeverAllowed(AttemptOutcome outcome)
    {
        foreach (PublishEvent publishEvent in Enum.GetValues<PublishEvent>())
        {
            Assert.False(OutcomeEventPairing.IsAllowed(outcome, publishEvent, true, false));
            Assert.False(OutcomeEventPairing.IsAllowed(outcome, publishEvent, false, false));
        }
    }

    [Fact]
    public void IsAllowed_ReconcileNoMatchWithAnyOutcome_IsNeverAllowed()
    {
        foreach (AttemptOutcome outcome in Enum.GetValues<AttemptOutcome>())
        {
            Assert.False(OutcomeEventPairing.IsAllowed(outcome, PublishEvent.ReconcileNoMatch, true, false));
            Assert.False(OutcomeEventPairing.IsAllowed(outcome, PublishEvent.ReconcileNoMatch, false, false));
        }
    }

    [Fact]
    public void IsAllowed_UndefinedOutcomeOrEvent_IsRefused()
    {
        Assert.False(OutcomeEventPairing.IsAllowed((AttemptOutcome)999, PublishEvent.Uncertain, true, false));
        Assert.False(OutcomeEventPairing.IsAllowed(AttemptOutcome.TimeoutAfterSend, (PublishEvent)999, true, false));
    }

    [Theory]
    [InlineData(PublishStatus.Preparing, RetryDecisionKind.RetryPreparation, AttemptOutcome.TransientFailure, false)]
    [InlineData(PublishStatus.Preparing, RetryDecisionKind.HoldRetriesExhausted, AttemptOutcome.RateLimited, false)]
    [InlineData(PublishStatus.Preparing, RetryDecisionKind.GiveUp, AttemptOutcome.PlatformRejected, false)]
    [InlineData(PublishStatus.Publishing, RetryDecisionKind.RetryPublication, AttemptOutcome.TransientFailure, true)]
    [InlineData(PublishStatus.Publishing, RetryDecisionKind.HoldRetriesExhausted, AttemptOutcome.RateLimited, true)]
    [InlineData(PublishStatus.Publishing, RetryDecisionKind.GiveUp, AttemptOutcome.InvalidToken, true)]
    [InlineData(PublishStatus.Publishing, RetryDecisionKind.Reconcile, AttemptOutcome.TimeoutAfterSend, true)]
    [InlineData(PublishStatus.Publishing, RetryDecisionKind.Reconcile, AttemptOutcome.ConnectionLostAfterSend, true)]
    [InlineData(PublishStatus.Publishing, RetryDecisionKind.Reconcile, AttemptOutcome.OutcomeUnknown, true)]
    public void IsAllowed_EventFromRetryPolicyToEvent_IsAllowedWithTheOutcomeThatProducedTheDecision(PublishStatus status, RetryDecisionKind kind, AttemptOutcome outcome, bool callStarted)
    {
        RetryDecision decision = kind switch
        {
            RetryDecisionKind.RetryPreparation => RetryDecision.RetryPreparation(0),
            RetryDecisionKind.RetryPublication => RetryDecision.RetryPublication(0),
            RetryDecisionKind.HoldRetriesExhausted => RetryDecision.HoldRetriesExhausted,
            RetryDecisionKind.GiveUp => RetryDecision.GiveUp,
            _ => RetryDecision.Reconcile,
        };
        PublishEvent? publishEvent = PublishRetryPolicy.ToEvent(status, decision);

        Assert.NotNull(publishEvent);
        Assert.True(OutcomeEventPairing.IsAllowed(outcome, publishEvent.Value, callStarted, hasRemotePostId: false));
    }

    [Theory]
    [InlineData(AttemptOutcome.TimeoutAfterSend, PublishEvent.PublicationRefusedRetry)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend, PublishEvent.PublicationRetriesExhausted)]
    [InlineData(AttemptOutcome.OutcomeUnknown, PublishEvent.PermanentFailure)]
    [InlineData(AttemptOutcome.OutcomeUnknown, PublishEvent.Hold)]
    public void IsPossible_UncertainOutcomeWithARetryGiveUpOrHoldEvent_IsFalse(AttemptOutcome outcome, PublishEvent publishEvent)
    {
        Assert.False(OutcomeEventPairing.IsPossible(outcome, publishEvent, hasRemotePostId: false));
    }

    /// <summary>The documented pairs, written out independently of the implementation.</summary>
    private static bool ExpectedAllowed(AttemptOutcome outcome, PublishEvent publishEvent, bool callStarted, bool hasPostId)
    {
        bool retryGiveUpOrHold = publishEvent is PublishEvent.PreparationRetry
            or PublishEvent.PreparationRetriesExhausted
            or PublishEvent.PublicationRefusedRetry
            or PublishEvent.PublicationRetriesExhausted
            or PublishEvent.PermanentFailure
            or PublishEvent.Hold
            or PublishEvent.Invalidated;
        if (hasPostId && retryGiveUpOrHold)
        {
            return false;
        }

        if (callStarted)
        {
            return (outcome == AttemptOutcome.Succeeded && publishEvent is PublishEvent.RemoteIdConfirmed or PublishEvent.ReconcileMatched)
                || (s_uncertain.Contains(outcome) && publishEvent == PublishEvent.Uncertain)
                || (s_refusals.Contains(outcome) && publishEvent is PublishEvent.PublicationRefusedRetry or PublishEvent.PublicationRetriesExhausted)
                || (s_rejections.Contains(outcome) && publishEvent == PublishEvent.PermanentFailure);
        }

        return (outcome == AttemptOutcome.Succeeded && publishEvent == PublishEvent.ContainerReady)
            || (s_refusals.Contains(outcome) && publishEvent is PublishEvent.PreparationRetry or PublishEvent.PreparationRetriesExhausted)
            || (s_rejections.Contains(outcome) && publishEvent == PublishEvent.PermanentFailure)
            || ((s_refusals.Contains(outcome) || s_rejections.Contains(outcome)) && publishEvent is PublishEvent.Hold or PublishEvent.Invalidated);
    }
}
