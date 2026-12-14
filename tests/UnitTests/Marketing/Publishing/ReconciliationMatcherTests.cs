using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="ReconciliationMatcher"/> and <see cref="CaptionFingerprint"/>.</summary>
public sealed class ReconciliationMatcherTests
{
    private const string Caption = "Come see us!";
    private static readonly Guid s_jobId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly TimeSpan s_window = TimeSpan.FromMinutes(10);
    private static readonly DateTimeOffset s_callStart = new(2027, 6, 1, 17, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Match_StoredRemoteIdPresentInList_ReturnsMatchedWithUrl()
    {
        PublishAttemptRecord attempt = Attempt(postId: "post-2");
        RemotePost[] posts = [Post("post-1", Caption), Post("post-2", "different", "https://example.test/p2")];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [attempt], posts, s_window);

        Assert.Equal(ReconciliationResult.Matched("post-2", "https://example.test/p2"), result);
    }

    [Fact]
    public void Match_StoredRemoteIdWinsOverCaption_IgnoresOtherCaptionMatches()
    {
        PublishAttemptRecord attempt = Attempt(postId: "post-2");
        RemotePost[] posts = [Post("post-1", Caption), Post("post-3", Caption), Post("post-2", null)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [attempt], posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
        Assert.Equal("post-2", result.RemoteId);
    }

    [Fact]
    public void Match_StoredRemoteIdAbsentFromList_ReturnsAmbiguousNotNoMatch()
    {
        PublishAttemptRecord attempt = Attempt(postId: "post-9");

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [attempt], [Post("post-1", Caption)], s_window);

        Assert.Equal(ReconciliationKind.Ambiguous, result.Kind);
        Assert.Null(result.RemoteId);
    }

    [Fact]
    public void Match_StoredRemoteIdAndEmptyList_ReturnsAmbiguous()
    {
        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt(postId: "post-9")], [], s_window);

        Assert.Equal(ReconciliationKind.Ambiguous, result.Kind);
    }

    [Fact]
    public void Match_StoredIdOfEarlierAttemptPresent_ReturnsMatched()
    {
        PublishAttemptRecord first = Attempt(postId: "post-1");
        PublishAttemptRecord repeat = Attempt(callStart: s_callStart.AddHours(3));

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [first, repeat], [Post("post-1", "other")], s_window);

        Assert.Equal(ReconciliationResult.Matched("post-1", null), result);
    }

    [Fact]
    public void Match_TwoAttemptsStoreDifferentPostIds_ReturnsAmbiguousEvenWhenBothListed()
    {
        PublishAttemptRecord first = Attempt(postId: "post-1");
        PublishAttemptRecord repeat = Attempt(postId: "post-2");

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [first, repeat], [Post("post-1", Caption), Post("post-2", Caption)], s_window);

        Assert.Equal(ReconciliationKind.Ambiguous, result.Kind);
    }

    [Fact]
    public void Match_TwoAttemptsStoreTheSamePostId_ReturnsMatched()
    {
        PublishAttemptRecord[] attempts = [Attempt(postId: "post-1"), Attempt(postId: "post-1")];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), attempts, [Post("post-1", Caption)], s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
    }

    [Fact]
    public void Match_NoIdAndOneCaptionMatchInWindow_ReturnsMatched()
    {
        RemotePost[] posts = [Post("post-1", "other caption"), Post("post-2", Caption, "https://example.test/p2", minutesFromCall: 3)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationResult.Matched("post-2", "https://example.test/p2"), result);
    }

    [Fact]
    public void Match_CaptionDiffersOnlyInLineEndingsAndOuterWhitespace_ReturnsMatched()
    {
        RemotePost[] posts = [Post("post-1", "  Come see us!\r\n ")];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot("Come see us!\n"), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
    }

    [Fact]
    public void Match_TwoCaptionMatchesInWindow_ReturnsAmbiguousNotNoMatch()
    {
        RemotePost[] posts = [Post("post-1", Caption), Post("post-2", Caption, minutesFromCall: 2)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationKind.Ambiguous, result.Kind);
        Assert.Null(result.RemoteId);
    }

    [Fact]
    public void Match_SameRemoteIdListedTwice_CountsOnePost()
    {
        RemotePost[] posts = [Post("post-1", Caption), Post("post-1", Caption)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
    }

    [Theory]
    [InlineData(-11)]
    [InlineData(11)]
    public void Match_CaptionMatchOutsideWindow_ReturnsNoMatch(int minutesFromCall)
    {
        RemotePost[] posts = [Post("post-1", Caption, minutesFromCall: minutesFromCall)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationKind.NoMatch, result.Kind);
    }

    [Theory]
    [InlineData(-10)]
    [InlineData(10)]
    public void Match_CaptionMatchOnWindowEdge_ReturnsMatched(int minutesFromCall)
    {
        RemotePost[] posts = [Post("post-1", Caption, minutesFromCall: minutesFromCall)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
    }

    [Fact]
    public void Match_NoPostsAtAll_ReturnsNoMatch()
    {
        Assert.Equal(ReconciliationKind.NoMatch, ReconciliationMatcher.Match(Snapshot(), [Attempt()], [], s_window).Kind);
    }

    [Fact]
    public void Match_ReadableDifferentCaptionInWindow_IsIgnoredAndReturnsNoMatch()
    {
        RemotePost[] posts = [Post("post-1", "A different post"), Post("post-2", "Another one", minutesFromCall: 4)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationKind.NoMatch, result.Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Match_InWindowPostWithUnreadableCaption_ReturnsAmbiguousNeverNoMatch(string? caption)
    {
        RemotePost[] posts = [Post("post-1", caption)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationKind.Ambiguous, result.Kind);
    }

    [Fact]
    public void Match_ReadOmittedEveryCaption_ReturnsAmbiguousNeverNoMatch()
    {
        RemotePost[] posts = [Post("post-1", null), Post("post-2", null, minutesFromCall: -3), Post("post-3", null, minutesFromCall: 8)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationKind.Ambiguous, result.Kind);
    }

    [Fact]
    public void Match_UnreadableCaptionOutsideWindow_IsIgnored()
    {
        RemotePost[] posts = [Post("post-1", null, minutesFromCall: 11), Post("post-2", null, minutesFromCall: -11)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationKind.NoMatch, result.Kind);
    }

    [Fact]
    public void Match_OneReadableMatchAndOneUnreadablePost_ReturnsAmbiguous()
    {
        RemotePost[] posts = [Post("post-1", Caption), Post("post-2", null, minutesFromCall: 1)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationKind.Ambiguous, result.Kind);
    }

    [Fact]
    public void Match_SamePostListedReadableAndUnreadable_CountsAsReadableMatch()
    {
        RemotePost[] posts = [Post("post-1", null), Post("post-1", Caption)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [Attempt()], posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
    }

    [Fact]
    public void Match_LatePostOfEarlierAttemptOutsideRepeatWindow_IsStillMatched()
    {
        PublishAttemptRecord first = Attempt();
        PublishAttemptRecord repeat = Attempt(callStart: s_callStart.AddHours(2));
        RemotePost[] posts = [Post("post-1", Caption, minutesFromCall: 5)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [first, repeat], posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
    }

    [Fact]
    public void Match_PostsInTwoAttemptWindows_ReturnsAmbiguous()
    {
        PublishAttemptRecord first = Attempt();
        PublishAttemptRecord repeat = Attempt(callStart: s_callStart.AddHours(2));
        RemotePost[] posts = [Post("post-1", Caption), Post("post-2", Caption, minutesFromCall: 120)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [first, repeat], posts, s_window);

        Assert.Equal(ReconciliationKind.Ambiguous, result.Kind);
    }

    [Fact]
    public void Match_PostBetweenTwoAttemptWindows_ReturnsNoMatch()
    {
        PublishAttemptRecord first = Attempt();
        PublishAttemptRecord repeat = Attempt(callStart: s_callStart.AddHours(2));
        RemotePost[] posts = [Post("post-1", Caption, minutesFromCall: 60)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [first, repeat], posts, s_window);

        Assert.Equal(ReconciliationKind.NoMatch, result.Kind);
    }

    [Fact]
    public void Match_AttemptOfAnotherPlatform_ThrowsInsteadOfFiltering()
    {
        PublishAttemptRecord facebook = Attempt(postId: "fb-post") with { Platform = PublishingPlatform.Facebook };

        Assert.Throws<ArgumentException>(() => ReconciliationMatcher.Match(Snapshot(), [facebook], [], s_window));
        Assert.Throws<ArgumentException>(() => ReconciliationMatcher.Match(Snapshot(), [facebook, Attempt()], [], s_window));
    }

    [Fact]
    public void Match_AttemptsOfTwoJobs_Throws()
    {
        PublishAttemptRecord otherJob = Attempt(postId: "post-1") with { JobId = Guid.NewGuid() };

        Assert.Throws<ArgumentException>(() => ReconciliationMatcher.Match(Snapshot(), [Attempt(), otherJob], [], s_window));
    }

    [Fact]
    public void Match_AttemptsOfTwoDestinations_Throws()
    {
        PublishAttemptRecord otherDestination = Attempt() with { Destination = "destination-2" };

        Assert.Throws<ArgumentException>(() => ReconciliationMatcher.Match(Snapshot(), [Attempt(), otherDestination], [], s_window));
    }

    [Fact]
    public void Match_DestinationsDifferingOnlyByCase_Throws()
    {
        // Destination ids are compared ordinally: two ids that differ only by case are different destinations.
        PublishAttemptRecord lower = Attempt() with { Destination = "destination-a" };
        PublishAttemptRecord upper = Attempt() with { Destination = "DESTINATION-A" };

        Assert.Throws<ArgumentException>(() => ReconciliationMatcher.Match(Snapshot(), [lower, upper], [], s_window));
        Assert.Throws<ArgumentException>(() => AttemptHistoryScope.EnsureSingleScope(lower.Platform, [lower, upper]));
    }

    [Fact]
    public void Match_NoAttemptAtAll_ReturnsAmbiguous()
    {
        Assert.Equal(ReconciliationKind.Ambiguous, ReconciliationMatcher.Match(Snapshot(), [], [], s_window).Kind);
    }

    [Fact]
    public void Match_NoPublishCallStart_UsesAttemptStartForWindow()
    {
        PublishAttemptRecord attempt = Attempt() with { PublishCallStartedAtUtc = null, StartedAtUtc = s_callStart.AddHours(1) };
        RemotePost[] posts = [Post("post-1", Caption, minutesFromCall: 60)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), [attempt], posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
    }

    [Fact]
    public void Match_NegativeWindow_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ReconciliationMatcher.Match(Snapshot(), [Attempt()], [], TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void Match_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => ReconciliationMatcher.Match(null!, [Attempt()], [], s_window));
        Assert.Throws<ArgumentNullException>(() => ReconciliationMatcher.Match(Snapshot(), null!, [], s_window));
        Assert.Throws<ArgumentNullException>(() => ReconciliationMatcher.Match(Snapshot(), [Attempt()], null!, s_window));
    }

    private static RemotePost Post(string id, string? caption, string? url = null, int minutesFromCall = 0) =>
        new(id, url, caption, s_callStart.AddMinutes(minutesFromCall));

    private static PublishAttemptRecord Attempt(string? postId = null, DateTimeOffset? callStart = null)
    {
        DateTimeOffset started = callStart ?? s_callStart;
        return new(
            Guid.NewGuid(),
            s_jobId,
            PublishingPlatform.Instagram,
            "destination-1",
            1,
            1,
            started.AddSeconds(-5),
            started,
            null,
            null,
            AttemptOutcome.Pending,
            null,
            postId);
    }

    private static ApprovalSnapshot Snapshot(string caption = Caption)
    {
        var content = new ApprovalContent(
            PublishingPlatform.Instagram,
            caption,
            new PreparedImageRef(Guid.Parse("11111111-1111-1111-1111-111111111111"), new string('a', 64)),
            s_callStart,
            SocialSourceType.Product,
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            null,
            [],
            new ImageRemediation(null, string.Empty, s_callStart.AddDays(-1)));
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint(caption: caption, planned: s_callStart);
        return ApprovalSnapshot.Create(content, s_callStart.AddDays(-1), fingerprint);
    }
}
