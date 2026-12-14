using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="PublishRetryPolicy"/>, <see cref="RetryLimits"/>, <see cref="RetryDecision"/> and <see cref="PublishAttemptRecord"/> validation.</summary>
public sealed class PublishRetryPolicyTests
{
    internal const string DefaultDestination = "destination-1";

    private const PublishingPlatform Facebook = PublishingPlatform.Facebook;
    private const PublishingPlatform Instagram = PublishingPlatform.Instagram;

    private static readonly Guid s_defaultJobId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly DateTimeOffset s_start = new(2027, 6, 1, 17, 0, 0, TimeSpan.Zero);
    private static readonly RetryLimits s_limits = new(3, 3);

    [Theory]
    [InlineData(AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.RateLimited)]
    public void Decide_PreparationFailureBelowMaximum_RetriesPreparationWithBackoffStep(AttemptOutcome last)
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Instagram, 1, AttemptOutcome.TransientFailure, callStarted: false),
            Attempt(Instagram, 2, last, callStarted: false),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(Instagram, attempts, last, s_limits);

        Assert.Equal(RetryDecision.RetryPreparation(1), decision);
    }

    [Fact]
    public void Decide_PreparationFailureAtMaximum_HoldsRetriesExhausted()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Instagram, 1, AttemptOutcome.TransientFailure, callStarted: false),
            Attempt(Instagram, 2, AttemptOutcome.TransientFailure, callStarted: false),
            Attempt(Instagram, 3, AttemptOutcome.TransientFailure, callStarted: false),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(Instagram, attempts, AttemptOutcome.TransientFailure, s_limits);

        Assert.Equal(RetryDecision.HoldRetriesExhausted, decision);
    }

    [Theory]
    [InlineData(AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.RateLimited)]
    public void Decide_PublicationRefusalBelowMaximumWithRepeatUnspent_RetriesPublicationInPlace(AttemptOutcome last)
    {
        PublishAttemptRecord attempt = Attempt(Facebook, 1, last);

        RetryDecision decision = PublishRetryPolicy.Decide(Facebook, [attempt], last, s_limits);

        Assert.Equal(RetryDecision.RetryPublication(0), decision);
    }

    [Fact]
    public void Decide_SecondPublicationRefusal_AdvancesBackoffStep()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Facebook, 1, AttemptOutcome.TransientFailure),
            Attempt(Facebook, 2, AttemptOutcome.RateLimited),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(Facebook, attempts, AttemptOutcome.RateLimited, s_limits);

        Assert.Equal(RetryDecision.RetryPublication(1), decision);
    }

    [Theory]
    [InlineData(AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.RateLimited)]
    public void Decide_PublicationRefusalAtPublicationMaximum_HoldsRetriesExhausted(AttemptOutcome last)
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Facebook, 1, AttemptOutcome.TransientFailure),
            Attempt(Facebook, 2, AttemptOutcome.TransientFailure),
            Attempt(Facebook, 3, last),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(Facebook, attempts, last, s_limits);

        Assert.Equal(RetryDecision.HoldRetriesExhausted, decision);
    }

    [Fact]
    public void Decide_PublicationMaximumOfOne_NeverRetriesARefusedPublishCall()
    {
        PublishAttemptRecord attempt = Attempt(Instagram, 1, AttemptOutcome.TransientFailure);

        RetryDecision decision = PublishRetryPolicy.Decide(Instagram, [attempt], AttemptOutcome.TransientFailure, new RetryLimits(3, 1));

        Assert.Equal(RetryDecision.HoldRetriesExhausted, decision);
    }

    [Fact]
    public void Decide_PreparationAttempts_DoNotConsumeThePublicationBudget()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Instagram, 1, AttemptOutcome.TransientFailure, callStarted: false),
            Attempt(Instagram, 2, AttemptOutcome.TransientFailure, callStarted: false),
            Attempt(Instagram, 3, AttemptOutcome.TransientFailure, callStarted: false),
            Attempt(Instagram, 4, AttemptOutcome.TransientFailure),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(Instagram, attempts, AttemptOutcome.TransientFailure, new RetryLimits(3, 2));

        Assert.Equal(RetryDecision.RetryPublication(0), decision);
    }

    [Fact]
    public void Decide_PublicationAttempts_DoNotConsumeThePreparationBudget()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Instagram, 1, AttemptOutcome.TransientFailure),
            Attempt(Instagram, 2, AttemptOutcome.TransientFailure),
            Attempt(Instagram, 3, AttemptOutcome.TransientFailure, callStarted: false),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(Instagram, attempts, AttemptOutcome.TransientFailure, new RetryLimits(2, 5));

        Assert.Equal(RetryDecision.RetryPreparation(0), decision);
    }

    [Theory]
    [InlineData(AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.RateLimited)]
    public void Decide_RefusalAfterTheAuthorisedRepeat_HoldsRetriesExhaustedEvenBelowTheMaximum(AttemptOutcome last)
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Facebook, 1, AttemptOutcome.ReconciledNoMatch),
            Attempt(Facebook, 2, last),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(Facebook, attempts, last, new RetryLimits(10, 10));

        Assert.Equal(RetryDecision.HoldRetriesExhausted, decision);
    }

    [Theory]
    [InlineData(AttemptOutcome.TimeoutAfterSend)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend)]
    [InlineData(AttemptOutcome.OutcomeUnknown)]
    [InlineData(AttemptOutcome.Pending)]
    public void Decide_UncertainOutcomeOnTheRepeat_Reconciles(AttemptOutcome last)
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Facebook, 1, AttemptOutcome.ReconciledNoMatch),
            Attempt(Facebook, 2, last),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(Facebook, attempts, last, s_limits);

        Assert.Equal(RetryDecision.Reconcile, decision);
    }

    [Fact]
    public void Decide_PreparationFailureAfterTheAuthorisedRepeat_StillRetriesPreparationWithinItsOwnBudget()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Instagram, 1, AttemptOutcome.ReconciledNoMatch),
            Attempt(Instagram, 2, AttemptOutcome.TransientFailure, callStarted: false),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(Instagram, attempts, AttemptOutcome.TransientFailure, s_limits);

        Assert.Equal(RetryDecision.RetryPreparation(0), decision);
    }

    [Theory]
    [InlineData(AttemptOutcome.TimeoutAfterSend, true)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend, true)]
    [InlineData(AttemptOutcome.OutcomeUnknown, true)]
    [InlineData(AttemptOutcome.Pending, true)]
    [InlineData(AttemptOutcome.TimeoutAfterSend, false)]
    [InlineData(AttemptOutcome.OutcomeUnknown, false)]
    public void Decide_PossiblyAcceptedOutcome_ReconcilesNeverRetries(AttemptOutcome last, bool callStarted)
    {
        PublishAttemptRecord attempt = Attempt(Facebook, 1, last, callStarted: callStarted);

        RetryDecision decision = PublishRetryPolicy.Decide(Facebook, [attempt], last, s_limits);

        Assert.Equal(RetryDecision.Reconcile, decision);
    }

    [Theory]
    [InlineData(AttemptOutcome.PlatformRejected)]
    [InlineData(AttemptOutcome.InvalidToken)]
    public void Decide_RejectionOrInvalidToken_GivesUp(AttemptOutcome last)
    {
        PublishAttemptRecord attempt = Attempt(Instagram, 1, last);

        RetryDecision decision = PublishRetryPolicy.Decide(Instagram, [attempt], last, s_limits);

        Assert.Equal(RetryDecision.GiveUp, decision);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Decide_RefusalWithReturnedRemotePostId_ReconcilesNotRetries(bool callStarted)
    {
        PublishAttemptRecord attempt = Attempt(Instagram, 1, AttemptOutcome.TransientFailure, postId: "post-1", callStarted: callStarted);

        RetryDecision decision = PublishRetryPolicy.Decide(Instagram, [attempt], AttemptOutcome.TransientFailure, s_limits);

        Assert.Equal(RetryDecision.Reconcile, decision);
    }

    [Fact]
    public void Decide_ContainerIdFromEarlierPreparation_DoesNotBlockAConfirmedPublicationRetry()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Instagram, 1, AttemptOutcome.TransientFailure, containerId: "container-1", callStarted: false),
            Attempt(Instagram, 2, AttemptOutcome.TransientFailure),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(Instagram, attempts, AttemptOutcome.TransientFailure, s_limits);

        Assert.Equal(RetryDecision.RetryPublication(0), decision);
    }

    [Fact]
    public void Decide_SamePlatformAlreadySucceeded_ReturnsAlreadyPublished()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Facebook, 1, AttemptOutcome.Succeeded, postId: "post-1"),
            Attempt(Facebook, 2, AttemptOutcome.TransientFailure),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(Facebook, attempts, AttemptOutcome.TransientFailure, s_limits);

        Assert.Equal(RetryDecision.AlreadyPublished, decision);
    }

    [Fact]
    public void Decide_LastOutcomeSucceeded_ReturnsAlreadyPublished()
    {
        PublishAttemptRecord attempt = Attempt(Instagram, 1, AttemptOutcome.Succeeded, "c", "post-1");

        RetryDecision decision = PublishRetryPolicy.Decide(Instagram, [attempt], AttemptOutcome.Succeeded, s_limits);

        Assert.Equal(RetryDecision.AlreadyPublished, decision);
    }

    [Fact]
    public void Decide_FacebookAndInstagramHistories_AreDecidedIndependently()
    {
        PublishAttemptRecord[] facebook =
        [
            Attempt(Facebook, 1, AttemptOutcome.ReconciledNoMatch),
            Attempt(Facebook, 2, AttemptOutcome.TransientFailure),
        ];
        PublishAttemptRecord[] instagram =
        [
            Attempt(Instagram, 1, AttemptOutcome.TransientFailure, jobId: Guid.NewGuid()),
        ];

        Assert.Equal(RetryDecision.HoldRetriesExhausted, PublishRetryPolicy.Decide(Facebook, facebook, AttemptOutcome.TransientFailure, s_limits));
        Assert.Equal(RetryDecision.RetryPublication(0), PublishRetryPolicy.Decide(Instagram, instagram, AttemptOutcome.TransientFailure, s_limits));
    }

    [Fact]
    public void Decide_HistoryMixingPlatforms_Throws()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Facebook, 1, AttemptOutcome.Succeeded, postId: "fb-post"),
            Attempt(Instagram, 2, AttemptOutcome.TransientFailure),
        ];

        Assert.Throws<ArgumentException>(() => PublishRetryPolicy.Decide(Instagram, attempts, AttemptOutcome.TransientFailure, s_limits));
        Assert.Throws<ArgumentException>(() => PublishRetryPolicy.Decide(Facebook, [Attempt(Instagram, 1, AttemptOutcome.TransientFailure)], AttemptOutcome.TransientFailure, s_limits));
    }

    [Fact]
    public void Decide_HistoryMixingJobs_Throws()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Facebook, 1, AttemptOutcome.ReconciledNoMatch, jobId: Guid.NewGuid()),
            Attempt(Facebook, 2, AttemptOutcome.TransientFailure),
        ];

        Assert.Throws<ArgumentException>(() => PublishRetryPolicy.Decide(Facebook, attempts, AttemptOutcome.TransientFailure, s_limits));
    }

    [Fact]
    public void Decide_HistoryMixingDestinations_Throws()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Facebook, 1, AttemptOutcome.TransientFailure, destination: "page-1"),
            Attempt(Facebook, 2, AttemptOutcome.TransientFailure, destination: "page-2"),
        ];

        Assert.Throws<ArgumentException>(() => PublishRetryPolicy.Decide(Facebook, attempts, AttemptOutcome.TransientFailure, s_limits));
    }

    [Fact]
    public void Decide_SeparateJobsOfTheSamePlatform_AreDecidedFromTheirOwnHistoryOnly()
    {
        Guid jobAId = Guid.NewGuid();
        PublishAttemptRecord[] jobA =
        [
            Attempt(Facebook, 1, AttemptOutcome.ReconciledNoMatch, jobId: jobAId),
            Attempt(Facebook, 2, AttemptOutcome.TransientFailure, jobId: jobAId),
        ];
        PublishAttemptRecord[] jobB = [Attempt(Facebook, 1, AttemptOutcome.TransientFailure, jobId: Guid.NewGuid())];

        Assert.Equal(RetryDecision.HoldRetriesExhausted, PublishRetryPolicy.Decide(Facebook, jobA, AttemptOutcome.TransientFailure, s_limits));
        Assert.Equal(RetryDecision.RetryPublication(0), PublishRetryPolicy.Decide(Facebook, jobB, AttemptOutcome.TransientFailure, s_limits));
    }

    [Theory]
    [InlineData(AttemptOutcome.Pending, AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.TimeoutAfterSend, AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend, AttemptOutcome.RateLimited)]
    [InlineData(AttemptOutcome.OutcomeUnknown, AttemptOutcome.RateLimited)]
    [InlineData((AttemptOutcome)99, AttemptOutcome.TransientFailure)]
    public void Decide_EarlierUnresolvedUncertainAttempt_LaterConfirmedRefusalStillReconciles(AttemptOutcome earlier, AttemptOutcome last)
    {
        foreach (bool callStarted in new[] { true, false })
        {
            PublishAttemptRecord[] attempts =
            [
                Attempt(Instagram, 1, earlier),
                Attempt(Instagram, 2, last, callStarted: callStarted),
            ];

            RetryDecision decision = PublishRetryPolicy.Decide(Instagram, attempts, last, new RetryLimits(5, 5));

            Assert.Equal(RetryDecision.Reconcile, decision);
        }
    }

    [Fact]
    public void Decide_NoAttemptAtAll_Throws()
    {
        Assert.Throws<ArgumentException>(() => PublishRetryPolicy.Decide(Facebook, [], AttemptOutcome.TransientFailure, s_limits));
    }

    [Fact]
    public void Decide_LastOutcomeDiffersFromLatestAttempt_Throws()
    {
        PublishAttemptRecord[] attempts = [Attempt(Facebook, 1, AttemptOutcome.TimeoutAfterSend)];

        Assert.Throws<ArgumentException>(() => PublishRetryPolicy.Decide(Facebook, attempts, AttemptOutcome.TransientFailure, s_limits));
    }

    [Fact]
    public void Decide_DuplicateAttemptNumber_Throws()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(Facebook, 1, AttemptOutcome.TransientFailure),
            Attempt(Facebook, 1, AttemptOutcome.TransientFailure),
        ];

        Assert.Throws<ArgumentException>(() => PublishRetryPolicy.Decide(Facebook, attempts, AttemptOutcome.TransientFailure, s_limits));
    }

    [Fact]
    public void Decide_DefaultLimits_Throws()
    {
        PublishAttemptRecord attempt = Attempt(Facebook, 1, AttemptOutcome.TransientFailure);

        Assert.Throws<ArgumentOutOfRangeException>(() => PublishRetryPolicy.Decide(Facebook, [attempt], AttemptOutcome.TransientFailure, default));
    }

    [Fact]
    public void Decide_NullAttempts_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => PublishRetryPolicy.Decide(Facebook, null!, AttemptOutcome.TransientFailure, s_limits));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, 3)]
    public void RetryLimits_MaximumBelowOne_Throws(int preparation, int publication)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RetryLimits(preparation, publication));
    }

    [Fact]
    public void ToEvent_Preparing_MapsEveryDecisionToItsEventOrNull()
    {
        Assert.Equal(PublishEvent.PreparationRetry, PublishRetryPolicy.ToEvent(PublishStatus.Preparing, RetryDecision.RetryPreparation(0)));
        Assert.Equal(PublishEvent.PreparationRetriesExhausted, PublishRetryPolicy.ToEvent(PublishStatus.Preparing, RetryDecision.HoldRetriesExhausted));
        Assert.Equal(PublishEvent.PermanentFailure, PublishRetryPolicy.ToEvent(PublishStatus.Preparing, RetryDecision.GiveUp));
        Assert.Null(PublishRetryPolicy.ToEvent(PublishStatus.Preparing, RetryDecision.RetryPublication(0)));
        Assert.Null(PublishRetryPolicy.ToEvent(PublishStatus.Preparing, RetryDecision.Reconcile));
        Assert.Null(PublishRetryPolicy.ToEvent(PublishStatus.Preparing, RetryDecision.AlreadyPublished));
    }

    [Fact]
    public void ToEvent_Publishing_MapsEveryDecisionToItsEventOrNull()
    {
        Assert.Equal(PublishEvent.PublicationRefusedRetry, PublishRetryPolicy.ToEvent(PublishStatus.Publishing, RetryDecision.RetryPublication(0)));
        Assert.Equal(PublishEvent.PublicationRetriesExhausted, PublishRetryPolicy.ToEvent(PublishStatus.Publishing, RetryDecision.HoldRetriesExhausted));
        Assert.Equal(PublishEvent.PermanentFailure, PublishRetryPolicy.ToEvent(PublishStatus.Publishing, RetryDecision.GiveUp));
        Assert.Equal(PublishEvent.Uncertain, PublishRetryPolicy.ToEvent(PublishStatus.Publishing, RetryDecision.Reconcile));
        Assert.Null(PublishRetryPolicy.ToEvent(PublishStatus.Publishing, RetryDecision.RetryPreparation(0)));
        Assert.Null(PublishRetryPolicy.ToEvent(PublishStatus.Publishing, RetryDecision.AlreadyPublished));
    }

    [Fact]
    public void ToEvent_OutcomeUnknownOrOtherStatus_NeverMapsToAnEvent()
    {
        foreach (PublishStatus status in Enum.GetValues<PublishStatus>().Where(s => s is not (PublishStatus.Preparing or PublishStatus.Publishing)))
        {
            foreach (RetryDecisionKind kind in Enum.GetValues<RetryDecisionKind>())
            {
                Assert.Null(PublishRetryPolicy.ToEvent(status, new RetryDecision(kind, 0)));
            }
        }
    }

    [Fact]
    public void ToEvent_EveryMappedEvent_IsAcceptedByTheMachineFromThatStatus()
    {
        foreach (PublishStatus status in new[] { PublishStatus.Preparing, PublishStatus.Publishing })
        {
            foreach (RetryDecisionKind kind in Enum.GetValues<RetryDecisionKind>())
            {
                PublishEvent? publishEvent = PublishRetryPolicy.ToEvent(status, new RetryDecision(kind, 0));
                if (publishEvent is { } mapped)
                {
                    Assert.True(PublishStatusMachine.Apply(status, mapped).IsAllowed);
                }
            }
        }
    }

    [Fact]
    public void ToEvent_RetiredOrUndefinedKind_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PublishRetryPolicy.ToEvent(PublishStatus.Publishing, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => PublishRetryPolicy.ToEvent(PublishStatus.Publishing, new RetryDecision((RetryDecisionKind)99, 0)));
    }

    [Fact]
    public void RetryDecisionKind_Values_ArePinned()
    {
        Assert.Equal(1, (int)RetryDecisionKind.Reconcile);
        Assert.Equal(2, (int)RetryDecisionKind.GiveUp);
        Assert.Equal(3, (int)RetryDecisionKind.AlreadyPublished);
        Assert.Equal(4, (int)RetryDecisionKind.RetryPreparation);
        Assert.Equal(5, (int)RetryDecisionKind.RetryPublication);
        Assert.Equal(6, (int)RetryDecisionKind.HoldRetriesExhausted);
        Assert.Equal(6, Enum.GetValues<RetryDecisionKind>().Length);
    }

    [Fact]
    public void AttemptOutcome_Values_ArePinned()
    {
        var expected = new Dictionary<AttemptOutcome, int>
        {
            [AttemptOutcome.Pending] = 0,
            [AttemptOutcome.Succeeded] = 1,
            [AttemptOutcome.TransientFailure] = 2,
            [AttemptOutcome.RateLimited] = 3,
            [AttemptOutcome.PlatformRejected] = 4,
            [AttemptOutcome.TimeoutAfterSend] = 5,
            [AttemptOutcome.ConnectionLostAfterSend] = 6,
            [AttemptOutcome.OutcomeUnknown] = 7,
            [AttemptOutcome.InvalidToken] = 8,
            [AttemptOutcome.ReconciledNoMatch] = 9,
        };

        Assert.Equal(expected.Count, Enum.GetValues<AttemptOutcome>().Length);
        foreach ((AttemptOutcome outcome, int value) in expected)
        {
            Assert.Equal(value, (int)outcome);
        }
    }

    [Fact]
    public void PublishAttemptRecord_EmptyJobIdOrBlankDestination_Throws()
    {
        PublishAttemptRecord valid = Attempt(Facebook, 1, AttemptOutcome.Pending);

        Assert.Throws<ArgumentException>(() => valid with { JobId = Guid.Empty });
        Assert.Throws<ArgumentException>(() => valid with { Destination = " " });
        Assert.Throws<ArgumentException>(() => valid with { Destination = string.Empty });
        Assert.Throws<ArgumentException>(() => valid with { Destination = null! });
        Assert.Throws<ArgumentException>(() => Build(Guid.Empty, "destination-1"));
        Assert.Throws<ArgumentException>(() => Build(Guid.NewGuid(), "  "));
        Assert.Throws<ArgumentException>(() => Build(Guid.NewGuid(), null!));
    }

    [Fact]
    public void PublishAttemptRecord_IsPublicationAttempt_FollowsPublishCallStart()
    {
        Assert.True(Attempt(Facebook, 1, AttemptOutcome.Pending).IsPublicationAttempt);
        Assert.False(Attempt(Facebook, 1, AttemptOutcome.Pending, callStarted: false).IsPublicationAttempt);
    }

    internal static PublishAttemptRecord Attempt(
        PublishingPlatform platform,
        int number,
        AttemptOutcome outcome,
        string? containerId = null,
        string? postId = null,
        Guid? jobId = null,
        string destination = DefaultDestination,
        bool callStarted = true)
    {
        DateTimeOffset? callStart = callStarted ? s_start : null;
        return new PublishAttemptRecord(
            Guid.NewGuid(),
            jobId ?? s_defaultJobId,
            platform,
            destination,
            number,
            number,
            s_start,
            callStart,
            s_start,
            s_start,
            outcome,
            containerId,
            postId);
    }

    private static PublishAttemptRecord Build(Guid jobId, string destination) =>
        new(Guid.NewGuid(), jobId, Facebook, destination, 1, 1, s_start, null, null, null, AttemptOutcome.Pending, null, null);
}
