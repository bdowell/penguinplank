using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="ReconciliationMatcher"/> and <see cref="CaptionFingerprint"/>.</summary>
public sealed class ReconciliationMatcherTests
{
    private const string Caption = "Come see us!";
    private static readonly TimeSpan s_window = TimeSpan.FromMinutes(10);
    private static readonly DateTimeOffset s_callStart = new(2027, 6, 1, 17, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Match_StoredRemoteIdPresentInList_ReturnsMatchedWithUrl()
    {
        PublishAttemptRecord attempt = Attempt(postId: "post-2");
        RemotePost[] posts = [Post("post-1", Caption), Post("post-2", "different", "https://example.test/p2")];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), attempt, posts, s_window);

        Assert.Equal(ReconciliationResult.Matched("post-2", "https://example.test/p2"), result);
    }

    [Fact]
    public void Match_StoredRemoteIdWinsOverCaption_IgnoresOtherCaptionMatches()
    {
        PublishAttemptRecord attempt = Attempt(postId: "post-2");
        RemotePost[] posts = [Post("post-1", Caption), Post("post-3", Caption), Post("post-2", null)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), attempt, posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
        Assert.Equal("post-2", result.RemoteId);
    }

    [Fact]
    public void Match_StoredRemoteIdAbsentFromList_ReturnsNoMatch()
    {
        PublishAttemptRecord attempt = Attempt(postId: "post-9");

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), attempt, [Post("post-1", Caption)], s_window);

        Assert.Equal(ReconciliationKind.NoMatch, result.Kind);
    }

    [Fact]
    public void Match_NoIdAndOneCaptionMatchInWindow_ReturnsMatched()
    {
        RemotePost[] posts = [Post("post-1", "other caption"), Post("post-2", Caption, "https://example.test/p2", minutesFromCall: 3)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), Attempt(), posts, s_window);

        Assert.Equal(ReconciliationResult.Matched("post-2", "https://example.test/p2"), result);
    }

    [Fact]
    public void Match_CaptionDiffersOnlyInLineEndingsAndOuterWhitespace_ReturnsMatched()
    {
        RemotePost[] posts = [Post("post-1", "  Come see us!\r\n ")];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot("Come see us!\n"), Attempt(), posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
    }

    [Fact]
    public void Match_TwoCaptionMatchesInWindow_ReturnsAmbiguousNotNoMatch()
    {
        RemotePost[] posts = [Post("post-1", Caption), Post("post-2", Caption, minutesFromCall: 2)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), Attempt(), posts, s_window);

        Assert.Equal(ReconciliationKind.Ambiguous, result.Kind);
        Assert.Null(result.RemoteId);
    }

    [Fact]
    public void Match_SameRemoteIdListedTwice_CountsOnePost()
    {
        RemotePost[] posts = [Post("post-1", Caption), Post("post-1", Caption)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), Attempt(), posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
    }

    [Theory]
    [InlineData(-11)]
    [InlineData(11)]
    public void Match_CaptionMatchOutsideWindow_ReturnsNoMatch(int minutesFromCall)
    {
        RemotePost[] posts = [Post("post-1", Caption, minutesFromCall: minutesFromCall)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), Attempt(), posts, s_window);

        Assert.Equal(ReconciliationKind.NoMatch, result.Kind);
    }

    [Theory]
    [InlineData(-10)]
    [InlineData(10)]
    public void Match_CaptionMatchOnWindowEdge_ReturnsMatched(int minutesFromCall)
    {
        RemotePost[] posts = [Post("post-1", Caption, minutesFromCall: minutesFromCall)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), Attempt(), posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
    }

    [Fact]
    public void Match_NoPostsOrNoCaptionMatch_ReturnsNoMatch()
    {
        Assert.Equal(ReconciliationKind.NoMatch, ReconciliationMatcher.Match(Snapshot(), Attempt(), [], s_window).Kind);
        Assert.Equal(ReconciliationKind.NoMatch, ReconciliationMatcher.Match(Snapshot(), Attempt(), [Post("post-1", "other"), Post("post-2", null)], s_window).Kind);
    }

    [Fact]
    public void Match_NoPublishCallStart_UsesAttemptStartForWindow()
    {
        PublishAttemptRecord attempt = Attempt() with { PublishCallStartedAtUtc = null, StartedAtUtc = s_callStart.AddHours(1) };
        RemotePost[] posts = [Post("post-1", Caption, minutesFromCall: 60)];

        ReconciliationResult result = ReconciliationMatcher.Match(Snapshot(), attempt, posts, s_window);

        Assert.Equal(ReconciliationKind.Matched, result.Kind);
    }

    [Fact]
    public void Match_NegativeWindow_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ReconciliationMatcher.Match(Snapshot(), Attempt(), [], TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void Match_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => ReconciliationMatcher.Match(null!, Attempt(), [], s_window));
        Assert.Throws<ArgumentNullException>(() => ReconciliationMatcher.Match(Snapshot(), null!, [], s_window));
        Assert.Throws<ArgumentNullException>(() => ReconciliationMatcher.Match(Snapshot(), Attempt(), null!, s_window));
    }

    private static RemotePost Post(string id, string? caption, string? url = null, int minutesFromCall = 0) =>
        new(id, url, caption, s_callStart.AddMinutes(minutesFromCall));

    private static PublishAttemptRecord Attempt(string? postId = null) =>
        new(
            Guid.NewGuid(),
            PublishingPlatform.Instagram,
            1,
            1,
            s_callStart.AddSeconds(-5),
            s_callStart,
            null,
            null,
            AttemptOutcome.Pending,
            null,
            postId);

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
