using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="PublishRetryPolicy"/>.</summary>
public sealed class PublishRetryPolicyTests
{
    private const int MaxAttempts = 3;
    private static readonly DateTimeOffset s_start = new(2027, 6, 1, 17, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.RateLimited)]
    public void Decide_ConfirmedTransientFailureBelowMaximum_RetriesNowWithBackoffStep(AttemptOutcome last)
    {
        PublishAttemptRecord attempt = Attempt(PublishingPlatform.Instagram, 1, last);

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Instagram, [attempt], last, MaxAttempts);

        Assert.Equal(RetryDecision.RetryNow(0), decision);
    }

    [Fact]
    public void Decide_SecondTransientFailure_AdvancesBackoffStep()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Instagram, 1, AttemptOutcome.TransientFailure),
            Attempt(PublishingPlatform.Instagram, 2, AttemptOutcome.TransientFailure),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Instagram, attempts, AttemptOutcome.TransientFailure, MaxAttempts);

        Assert.Equal(RetryDecision.RetryNow(1), decision);
    }

    [Theory]
    [InlineData(AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.RateLimited)]
    public void Decide_TransientFailureAtMaximum_GivesUp(AttemptOutcome last)
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Facebook, 1, AttemptOutcome.TransientFailure),
            Attempt(PublishingPlatform.Facebook, 2, AttemptOutcome.TransientFailure),
            Attempt(PublishingPlatform.Facebook, 3, last),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, attempts, last, MaxAttempts);

        Assert.Equal(RetryDecision.GiveUp, decision);
    }

    [Theory]
    [InlineData(AttemptOutcome.TimeoutAfterSend)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend)]
    [InlineData(AttemptOutcome.OutcomeUnknown)]
    [InlineData(AttemptOutcome.Pending)]
    public void Decide_PossiblyAcceptedOutcome_ReconcilesNeverRetries(AttemptOutcome last)
    {
        PublishAttemptRecord attempt = Attempt(PublishingPlatform.Facebook, 1, last);

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, [attempt], last, MaxAttempts);

        Assert.Equal(RetryDecision.Reconcile, decision);
    }

    [Theory]
    [InlineData(AttemptOutcome.PlatformRejected)]
    [InlineData(AttemptOutcome.InvalidToken)]
    public void Decide_RejectionOrInvalidToken_GivesUp(AttemptOutcome last)
    {
        PublishAttemptRecord attempt = Attempt(PublishingPlatform.Instagram, 1, last);

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Instagram, [attempt], last, MaxAttempts);

        Assert.Equal(RetryDecision.GiveUp, decision);
    }

    [Theory]
    [InlineData(null, "post-1")]
    [InlineData("container-1", null)]
    public void Decide_TransientFailureWithReturnedRemoteId_ReconcilesNotRetries(string? containerId, string? postId)
    {
        PublishAttemptRecord attempt = Attempt(PublishingPlatform.Instagram, 1, AttemptOutcome.TransientFailure, containerId, postId);

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Instagram, [attempt], AttemptOutcome.TransientFailure, MaxAttempts);

        Assert.Equal(RetryDecision.Reconcile, decision);
    }

    [Fact]
    public void Decide_SamePlatformAlreadySucceeded_ReturnsAlreadyPublished()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Facebook, 1, AttemptOutcome.Succeeded, null, "post-1"),
            Attempt(PublishingPlatform.Facebook, 2, AttemptOutcome.TransientFailure),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, attempts, AttemptOutcome.TransientFailure, MaxAttempts);

        Assert.Equal(RetryDecision.AlreadyPublished, decision);
    }

    [Fact]
    public void Decide_LastOutcomeSucceeded_ReturnsAlreadyPublished()
    {
        PublishAttemptRecord attempt = Attempt(PublishingPlatform.Instagram, 1, AttemptOutcome.Succeeded, "c", "post-1");

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Instagram, [attempt], AttemptOutcome.Succeeded, MaxAttempts);

        Assert.Equal(RetryDecision.AlreadyPublished, decision);
    }

    [Fact]
    public void Decide_FacebookOutcomes_DoNotInfluenceInstagram()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Facebook, 1, AttemptOutcome.Succeeded, null, "fb-post"),
            Attempt(PublishingPlatform.Facebook, 2, AttemptOutcome.TimeoutAfterSend),
            Attempt(PublishingPlatform.Instagram, 1, AttemptOutcome.TransientFailure),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Instagram, attempts, AttemptOutcome.TransientFailure, MaxAttempts);

        Assert.Equal(RetryDecision.RetryNow(0), decision);
    }

    [Fact]
    public void Decide_InstagramOutcomes_DoNotInfluenceFacebook()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Instagram, 1, AttemptOutcome.TransientFailure, "container-1", null),
            Attempt(PublishingPlatform.Instagram, 2, AttemptOutcome.TransientFailure),
            Attempt(PublishingPlatform.Instagram, 3, AttemptOutcome.TransientFailure),
            Attempt(PublishingPlatform.Facebook, 1, AttemptOutcome.TransientFailure),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, attempts, AttemptOutcome.TransientFailure, MaxAttempts);

        Assert.Equal(RetryDecision.RetryNow(0), decision);
    }

    [Fact]
    public void Decide_EveryOutcomeAndAttemptCount_RetriesOnlyBelowMaximumWithoutRemoteId()
    {
        foreach (AttemptOutcome last in Enum.GetValues<AttemptOutcome>())
        {
            for (int count = 1; count <= 5; count++)
            {
                PublishAttemptRecord[] attempts = [.. Enumerable.Range(1, count).Select(n => Attempt(PublishingPlatform.Facebook, n, AttemptOutcome.TransientFailure))];

                RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, attempts, last, MaxAttempts);

                if (decision.Kind == RetryDecisionKind.RetryNow)
                {
                    Assert.True(last is AttemptOutcome.TransientFailure or AttemptOutcome.RateLimited);
                    Assert.True(count < MaxAttempts);
                }
            }
        }
    }

    [Fact]
    public void Decide_TwoTimeoutsThenRateLimited_ReconcilesNotRetries()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Facebook, 1, AttemptOutcome.TimeoutAfterSend),
            Attempt(PublishingPlatform.Facebook, 2, AttemptOutcome.TimeoutAfterSend),
            Attempt(PublishingPlatform.Facebook, 3, AttemptOutcome.RateLimited),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, attempts, AttemptOutcome.RateLimited, 5);

        Assert.Equal(RetryDecision.Reconcile, decision);
    }

    [Theory]
    [InlineData(AttemptOutcome.Pending, AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.TimeoutAfterSend, AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.ConnectionLostAfterSend, AttemptOutcome.RateLimited)]
    [InlineData(AttemptOutcome.OutcomeUnknown, AttemptOutcome.RateLimited)]
    [InlineData((AttemptOutcome)99, AttemptOutcome.TransientFailure)]
    public void Decide_EarlierUnresolvedUncertainAttempt_LaterConfirmedFailureStillReconciles(AttemptOutcome earlier, AttemptOutcome last)
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Instagram, 1, earlier),
            Attempt(PublishingPlatform.Instagram, 2, last),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Instagram, attempts, last, 5);

        Assert.Equal(RetryDecision.Reconcile, decision);
    }

    [Theory]
    [InlineData(AttemptOutcome.TransientFailure)]
    [InlineData(AttemptOutcome.RateLimited)]
    public void Decide_EarlierUncertainAttemptResolvedByReconciledNoMatch_RetriesNow(AttemptOutcome last)
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Facebook, 1, AttemptOutcome.ReconciledNoMatch),
            Attempt(PublishingPlatform.Facebook, 2, last),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, attempts, last, 5);

        Assert.Equal(RetryDecision.RetryNow(1), decision);
    }

    [Fact]
    public void Decide_UnresolvedInstagramAttempt_DoesNotBlockFacebookRetry()
    {
        PublishAttemptRecord[] attempts =
        [
            Attempt(PublishingPlatform.Instagram, 1, AttemptOutcome.OutcomeUnknown),
            Attempt(PublishingPlatform.Facebook, 1, AttemptOutcome.RateLimited),
        ];

        RetryDecision decision = PublishRetryPolicy.Decide(PublishingPlatform.Facebook, attempts, AttemptOutcome.RateLimited, MaxAttempts);

        Assert.Equal(RetryDecision.RetryNow(0), decision);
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
    public void Decide_MaxAttemptsBelowOne_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PublishRetryPolicy.Decide(PublishingPlatform.Facebook, [], AttemptOutcome.TransientFailure, 0));
    }

    [Fact]
    public void Decide_NullAttempts_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => PublishRetryPolicy.Decide(PublishingPlatform.Facebook, null!, AttemptOutcome.TransientFailure, MaxAttempts));
    }

    internal static PublishAttemptRecord Attempt(
        PublishingPlatform platform,
        int number,
        AttemptOutcome outcome,
        string? containerId = null,
        string? postId = null)
    {
        return new PublishAttemptRecord(
            Guid.NewGuid(),
            platform,
            number,
            number,
            s_start,
            s_start,
            s_start,
            s_start,
            outcome,
            containerId,
            postId);
    }
}
