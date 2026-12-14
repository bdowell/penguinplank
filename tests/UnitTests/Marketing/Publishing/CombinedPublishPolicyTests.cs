using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Properties 24, 28 and 29: combined retry, repeat, reconciliation and status policies**
/// <para>
/// Drives <see cref="PublishFlowSimulation"/>, which uses only <see cref="PublishRetryPolicy"/>,
/// <see cref="RepeatAttemptPolicy"/>, <see cref="ReconciliationMatcher"/> and <see cref="PublishStatusMachine"/>.
/// </para>
/// Validates: Requirements 17.1, 17.3, 17.4, 17.6, 17.7, 17.9, 17.10, 17.16, 17.22, 17.23, 17.24, 17.25, 17.26, 17.27, 17.28
/// </summary>
public sealed class CombinedPublishPolicyTests
{
    private const int Iterations = 1000;
    private const PublishingPlatform Facebook = PublishingPlatform.Facebook;
    private const PublishingPlatform Instagram = PublishingPlatform.Instagram;

    private static readonly RetryLimits s_limits = new(3, 3);

    private static SimulationResult Run(PublishingPlatform platform, RetryLimits limits, params SimulationStep[] steps) =>
        Run(Guid.NewGuid(), platform, "destination-1", limits, steps);

    private static SimulationResult Run(Guid jobId, PublishingPlatform platform, string destination, RetryLimits limits, params SimulationStep[] steps) =>
        new PublishFlowSimulation(jobId, platform, destination, limits).Run(new ScriptedWorld(steps));

    [Theory]
    [InlineData(PublishingPlatform.Facebook)]
    [InlineData(PublishingPlatform.Instagram)]
    public void Run_UnknownOutcomeThenConfirmedNoMatch_AllowsExactlyOneRepeat(PublishingPlatform platform)
    {
        SimulationResult result = Run(
            platform,
            s_limits,
            SimulationStep.PrepOk,
            SimulationStep.SendTimeout,
            SimulationStep.ReadNoMatch,
            SimulationStep.PrepOk,
            SimulationStep.SendSucceeded);

        Assert.Empty(result.Violations);
        Assert.Equal(PublishStatus.Published, result.Status);
        Assert.Equal(2, result.PublicationCalls);
        Assert.Single(result.Events, PublishEvent.ReconcileNoMatch);
        Assert.Equal(AttemptOutcome.ReconciledNoMatch, result.History[0].Outcome);
    }

    [Theory]
    [InlineData(SimulationStep.SendTransient)]
    [InlineData(SimulationStep.SendRateLimited)]
    public void Run_RepeatThenConfirmedRefusal_HoldsRetriesExhaustedWithoutAnotherCall(SimulationStep refusal)
    {
        SimulationResult result = Run(
            Facebook,
            new RetryLimits(3, 10),
            SimulationStep.PrepOk,
            SimulationStep.SendTimeout,
            SimulationStep.ReadNoMatch,
            SimulationStep.PrepOk,
            refusal,
            SimulationStep.PrepOk,
            SimulationStep.SendSucceeded);

        Assert.Empty(result.Violations);
        Assert.Equal(PublishStatus.Held, result.Status);
        Assert.Equal(HoldReason.RetriesExhausted, result.HoldReason);
        Assert.Equal(PublishEvent.PublicationRetriesExhausted, result.Events.Last());
        Assert.Equal(2, result.PublicationCalls);
        Assert.Equal(RetryDecisionKind.HoldRetriesExhausted, result.Decisions[^1]);
        Assert.Equal(0, result.CountDecided(RetryDecisionKind.RetryPublication));
    }

    [Theory]
    [InlineData(SimulationStep.SendTimeout)]
    [InlineData(SimulationStep.SendConnectionLost)]
    [InlineData(SimulationStep.SendUnknown)]
    public void Run_RepeatThenAnotherUncertainOutcome_StaysUnknownAndRequiresTheOwner(SimulationStep uncertain)
    {
        SimulationResult result = Run(
            Instagram,
            s_limits,
            SimulationStep.PrepOk,
            SimulationStep.SendTimeout,
            SimulationStep.ReadNoMatch,
            SimulationStep.PrepOk,
            uncertain,
            SimulationStep.ReadNoMatch,
            SimulationStep.PrepOk,
            SimulationStep.SendSucceeded);

        Assert.Empty(result.Violations);
        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, result.Status);
        Assert.True(result.OwnerResolutionRequired);
        Assert.Equal(2, result.PublicationCalls);
        Assert.Equal(RetryDecisionKind.Reconcile, result.Decisions[^1]);
        Assert.Equal(RepeatAttemptDecision.OwnerResolutionRequired, RepeatAttemptPolicy.Decide(Instagram, result.History));
        Assert.Single(result.Events, PublishEvent.ReconcileNoMatch);
    }

    [Fact]
    public void Run_RepeatThenUncertainThenMatchedRead_PublishesWithoutAnotherCall()
    {
        SimulationResult result = Run(
            Facebook,
            s_limits,
            SimulationStep.PrepOk,
            SimulationStep.SendUnknown,
            SimulationStep.ReadNoMatch,
            SimulationStep.PrepOk,
            SimulationStep.SendTimeout,
            SimulationStep.ReadMatched);

        Assert.Empty(result.Violations);
        Assert.Equal(PublishStatus.Published, result.Status);
        Assert.Equal(2, result.PublicationCalls);
    }

    [Fact]
    public void Run_AmbiguousRead_KeepsTheJobUnknownForTheOwner()
    {
        SimulationResult result = Run(
            Facebook,
            s_limits,
            SimulationStep.PrepOk,
            SimulationStep.SendTimeout,
            SimulationStep.ReadAmbiguous,
            SimulationStep.PrepOk,
            SimulationStep.SendSucceeded);

        Assert.Empty(result.Violations);
        Assert.Equal(PublishStatus.PublishingOutcomeUnknown, result.Status);
        Assert.True(result.OwnerResolutionRequired);
        Assert.Equal(1, result.PublicationCalls);
    }

    [Fact]
    public void Run_PreparationFailuresBeforeAnyPublishCall_RetryPreparationAndKeepTheRepeatBudget()
    {
        SimulationResult result = Run(
            Instagram,
            s_limits,
            SimulationStep.PrepTransient,
            SimulationStep.PrepRateLimited,
            SimulationStep.PrepOk,
            SimulationStep.SendTimeout,
            SimulationStep.ReadNoMatch,
            SimulationStep.PrepOk,
            SimulationStep.SendSucceeded);

        Assert.Empty(result.Violations);
        Assert.Equal(PublishStatus.Published, result.Status);
        Assert.Equal(2, result.CountDecided(RetryDecisionKind.RetryPreparation));
        Assert.Equal(2, result.PublicationCalls);
        Assert.Equal(2, result.Events.Count(e => e == PublishEvent.PreparationRetry));
        Assert.Equal(1, result.History.Count(a => a.Outcome == AttemptOutcome.ReconciledNoMatch));
    }

    [Fact]
    public void Run_PreparationBudgetSpent_HoldsRetriesExhaustedWithoutAnyPublishCall()
    {
        SimulationResult result = Run(
            Instagram,
            new RetryLimits(2, 5),
            SimulationStep.PrepTransient,
            SimulationStep.PrepTransient,
            SimulationStep.PrepOk,
            SimulationStep.SendSucceeded);

        Assert.Empty(result.Violations);
        Assert.Equal(PublishStatus.Held, result.Status);
        Assert.Equal(HoldReason.RetriesExhausted, result.HoldReason);
        Assert.Equal(PublishEvent.PreparationRetriesExhausted, result.Events.Last());
        Assert.Equal(0, result.PublicationCalls);
    }

    [Fact]
    public void Run_ConfirmedRefusalBeforeTheRepeat_IsRetriedInPlaceWithinThePublicationBudget()
    {
        SimulationResult result = Run(
            Facebook,
            s_limits,
            SimulationStep.PrepOk,
            SimulationStep.SendTransient,
            SimulationStep.PrepOk,
            SimulationStep.SendRateLimited,
            SimulationStep.PrepOk,
            SimulationStep.SendSucceeded);

        Assert.Empty(result.Violations);
        Assert.Equal(PublishStatus.Published, result.Status);
        Assert.Equal(3, result.PublicationCalls);
        Assert.Equal(2, result.Events.Count(e => e == PublishEvent.PublicationRefusedRetry));
    }

    [Fact]
    public void Run_PublicationBudgetSpentByRefusals_HoldsRetriesExhausted()
    {
        SimulationResult result = Run(
            Facebook,
            new RetryLimits(3, 2),
            SimulationStep.PrepOk,
            SimulationStep.SendTransient,
            SimulationStep.PrepOk,
            SimulationStep.SendTransient,
            SimulationStep.PrepOk,
            SimulationStep.SendSucceeded);

        Assert.Empty(result.Violations);
        Assert.Equal(PublishStatus.Held, result.Status);
        Assert.Equal(PublishEvent.PublicationRetriesExhausted, result.Events.Last());
        Assert.Equal(2, result.PublicationCalls);
    }

    [Theory]
    [InlineData(SimulationStep.SendRejected)]
    [InlineData(SimulationStep.SendInvalidToken)]
    public void Run_RejectionOrInvalidToken_FailsTheJobWithoutRetry(SimulationStep rejection)
    {
        SimulationResult result = Run(Instagram, s_limits, SimulationStep.PrepOk, rejection, SimulationStep.PrepOk, SimulationStep.SendSucceeded);

        Assert.Empty(result.Violations);
        Assert.Equal(PublishStatus.Failed, result.Status);
        Assert.Equal(1, result.PublicationCalls);
    }

    [Fact]
    public void Run_OneRefusalThenUncertainThenNoMatch_StillGetsExactlyOneRepeat()
    {
        SimulationResult result = Run(
            Facebook,
            s_limits,
            SimulationStep.PrepOk,
            SimulationStep.SendTransient,
            SimulationStep.PrepOk,
            SimulationStep.SendTimeout,
            SimulationStep.ReadNoMatch,
            SimulationStep.PrepOk,
            SimulationStep.SendRateLimited,
            SimulationStep.PrepOk,
            SimulationStep.SendSucceeded);

        Assert.Empty(result.Violations);
        Assert.Equal(PublishStatus.Held, result.Status);
        Assert.Equal(3, result.PublicationCalls);
    }

    [Fact]
    public void Run_FacebookExhaustedAndInstagramHealthy_AreIndependent()
    {
        SimulationResult facebook = Run(
            Facebook,
            s_limits,
            SimulationStep.PrepOk,
            SimulationStep.SendTimeout,
            SimulationStep.ReadNoMatch,
            SimulationStep.PrepOk,
            SimulationStep.SendTransient);
        SimulationResult instagram = Run(
            Instagram,
            s_limits,
            SimulationStep.PrepOk,
            SimulationStep.SendTimeout,
            SimulationStep.ReadNoMatch,
            SimulationStep.PrepOk,
            SimulationStep.SendSucceeded);

        Assert.Equal(PublishStatus.Held, facebook.Status);
        Assert.Equal(PublishStatus.Published, instagram.Status);
        Assert.Equal(1, instagram.History.Count(a => a.Outcome == AttemptOutcome.ReconciledNoMatch));
    }

    [Fact]
    public void Run_SeparateJobsOfTheSamePlatform_HistoryOfOneNeverChangesTheOther()
    {
        SimulationStep[] steps = [SimulationStep.PrepOk, SimulationStep.SendTimeout, SimulationStep.ReadNoMatch, SimulationStep.PrepOk, SimulationStep.SendSucceeded];
        SimulationResult jobA = Run(Facebook, new RetryLimits(1, 1), SimulationStep.PrepOk, SimulationStep.SendTimeout, SimulationStep.ReadNoMatch, SimulationStep.PrepOk, SimulationStep.SendTransient);
        SimulationResult jobB = Run(Facebook, s_limits, steps);
        SimulationResult jobBAlone = Run(Facebook, s_limits, steps);

        Assert.Equal(PublishStatus.Held, jobA.Status);
        Assert.Equal(PublishStatus.Published, jobB.Status);
        Assert.Equal(jobBAlone.Transitions, jobB.Transitions);
        Assert.Equal(jobBAlone.Decisions, jobB.Decisions);
    }

    [Fact]
    public void Decide_HistoriesOfTwoJobsMergedInOneList_Throws()
    {
        SimulationResult jobA = Run(Facebook, s_limits, SimulationStep.PrepOk, SimulationStep.SendTimeout, SimulationStep.ReadNoMatch, SimulationStep.PrepOk, SimulationStep.SendTransient);
        SimulationResult jobB = Run(Facebook, s_limits, SimulationStep.PrepOk, SimulationStep.SendTransient);
        List<PublishAttemptRecord> merged = [.. jobA.History, .. jobB.History.Select(a => a with { AttemptNumber = a.AttemptNumber + 10 })];

        Assert.Throws<ArgumentException>(() => PublishRetryPolicy.Decide(Facebook, merged, merged[^1].Outcome, s_limits));
        Assert.Throws<ArgumentException>(() => RepeatAttemptPolicy.Decide(Facebook, merged));
    }

    [Fact]
    public void Run_TwoDestinationsOfTheSamePlatform_AreIndependentJobs()
    {
        Guid jobId = Guid.NewGuid();
        SimulationResult pageOne = Run(jobId, Facebook, "page-1", s_limits, SimulationStep.PrepOk, SimulationStep.SendTimeout, SimulationStep.ReadNoMatch, SimulationStep.PrepOk, SimulationStep.SendTransient);
        SimulationResult pageTwo = Run(jobId, Facebook, "page-2", s_limits, SimulationStep.PrepOk, SimulationStep.SendTransient, SimulationStep.PrepOk, SimulationStep.SendSucceeded);
        List<PublishAttemptRecord> merged = [.. pageOne.History, .. pageTwo.History.Select(a => a with { AttemptNumber = a.AttemptNumber + 10 })];

        Assert.Equal(PublishStatus.Held, pageOne.Status);
        Assert.Equal(PublishStatus.Published, pageTwo.Status);
        Assert.Throws<ArgumentException>(() => RepeatAttemptPolicy.Decide(Facebook, merged));
    }

    [Fact]
    public void Run_ScriptedWorldGivenAStepOfTheWrongStage_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Run(Facebook, s_limits, SimulationStep.SendSucceeded));
    }

    [Fact]
    public void Run_AnyRandomWorld_NeverBreaksTheRetryAndRepeatInvariants()
    {
        Gen.Select(
                Gen.OneOfConst(Facebook, Instagram),
                Gen.Int[1, 6],
                Gen.Int[1, 6],
                Gen.Int[0, 1000].List[0, 40])
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, int preparationMax, int publicationMax, List<int> raw) = sample;
                    var limits = new RetryLimits(preparationMax, publicationMax);

                    SimulationResult result = new PublishFlowSimulation(Guid.NewGuid(), platform, "destination-1", limits).Run(new RandomWorld(raw));

                    return HoldsInvariants(result, limits);
                },
                iter: Iterations);
    }

    [Fact]
    public void Run_AdversarialUncertainHeavyWorld_NeverRepeatsMoreThanOncePerJob()
    {
        // Mostly uncertain sends and no-match reads: the shape that could restore the repeat if any policy were wrong.
        Gen.Select(Gen.OneOfConst(Facebook, Instagram), Gen.Int[1, 10], Gen.Int[1, 10], Gen.Int[0, 1000].List[0, 60])
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, int preparationMax, int publicationMax, List<int> raw) = sample;
                    var limits = new RetryLimits(preparationMax, publicationMax);

                    SimulationResult result = new PublishFlowSimulation(Guid.NewGuid(), platform, "destination-1", limits).Run(new RandomWorld(raw, uncertainHeavy: true));

                    return HoldsInvariants(result, limits);
                },
                iter: Iterations);
    }

    [Fact]
    public void Run_JobBAfterJobA_IsIdenticalToJobBAloneAndTheirHistoriesCannotBeMixed()
    {
        Gen.Select(
                Gen.OneOfConst(Facebook, Instagram),
                Gen.Int[1, 6],
                Gen.Int[1, 6],
                Gen.Int[0, 1000].List[1, 30],
                Gen.Int[0, 1000].List[1, 30])
            .Sample(
                sample =>
                {
                    (PublishingPlatform platform, int preparationMax, int publicationMax, List<int> rawA, List<int> rawB) = sample;
                    var limits = new RetryLimits(preparationMax, publicationMax);
                    Guid jobB = Guid.NewGuid();

                    SimulationResult a = new PublishFlowSimulation(Guid.NewGuid(), platform, "destination-1", limits).Run(new RandomWorld(rawA));
                    SimulationResult afterA = new PublishFlowSimulation(jobB, platform, "destination-1", limits).Run(new RandomWorld(rawB));
                    SimulationResult alone = new PublishFlowSimulation(jobB, platform, "destination-1", limits).Run(new RandomWorld(rawB));

                    List<PublishAttemptRecord> merged = [.. a.History, .. afterA.History.Select(r => r with { AttemptNumber = r.AttemptNumber + 100 })];
                    bool mixedRejected = a.History.Count == 0 || afterA.History.Count == 0
                        || (Throws(() => RepeatAttemptPolicy.Decide(platform, merged)) && Throws(() => ReconciliationMatcherScope(platform, merged)));

                    return afterA.Status == alone.Status
                        && afterA.PublicationCalls == alone.PublicationCalls
                        && afterA.Transitions.SequenceEqual(alone.Transitions)
                        && afterA.Decisions.SequenceEqual(alone.Decisions)
                        && mixedRejected;
                },
                iter: Iterations);
    }

    private static void ReconciliationMatcherScope(PublishingPlatform platform, IReadOnlyList<PublishAttemptRecord> attempts) =>
        AttemptHistoryScope.EnsureSingleScope(platform, attempts);

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static bool HoldsInvariants(SimulationResult result, RetryLimits limits)
    {
        IReadOnlyList<PublishAttemptRecord> history = result.History;
        int repeatMarkers = history.Count(a => a.Outcome == AttemptOutcome.ReconciledNoMatch);
        int markerIndex = history.ToList().FindIndex(a => a.Outcome == AttemptOutcome.ReconciledNoMatch);
        int publicationsAfterMarker = markerIndex < 0 ? 0 : history.Skip(markerIndex + 1).Count(a => a.IsPublicationAttempt);
        int failedPreparations = history.Count(a => !a.IsPublicationAttempt);
        bool leftUnknownOnlyByReconciliation = result.Transitions
            .Where(t => t.From == PublishStatus.PublishingOutcomeUnknown)
            .All(t => t.Event is PublishEvent.ReconcileMatched or PublishEvent.ReconcileNoMatch);
        bool retryEventsOnlyAfterKnownRefusal = result.Transitions
            .Where(t => t.Event is PublishEvent.PublicationRefusedRetry or PublishEvent.PublicationRetriesExhausted)
            .All(t => t.From == PublishStatus.Publishing);
        int repeatTransition = result.Transitions.ToList().FindIndex(t => t.Event == PublishEvent.ReconcileNoMatch);
        bool noRetryAfterSpentRepeat = repeatTransition < 0
            || !result.Transitions.Skip(repeatTransition + 1).Any(t => t.Event == PublishEvent.PublicationRefusedRetry);

        return result.Violations.Count == 0
            && repeatMarkers <= 1
            && publicationsAfterMarker <= 1
            && result.PublicationCalls <= limits.MaxPublicationAttempts + 1
            && failedPreparations <= limits.MaxPreparationAttempts
            && leftUnknownOnlyByReconciliation
            && retryEventsOnlyAfterKnownRefusal
            && noRetryAfterSpentRepeat
            && (result.Status != PublishStatus.Held || result.HoldReason == HoldReason.RetriesExhausted);
    }
}
