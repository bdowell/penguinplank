using PenguinPlank.Web.Api;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Tests of the shared idempotency-key reuse and stale-edit handling (requirement 16.8).</summary>
public sealed class CommandKeyTrackerTests
{
    [Theory]
    [InlineData(ApiErrorKind.Connectivity)]
    [InlineData(ApiErrorKind.Server)]
    [InlineData(ApiErrorKind.Unexpected)]
    [InlineData(ApiErrorKind.RateLimited)]
    public void KeyFor_SameCommandAfterUnknownOutcome_ReusesKey(ApiErrorKind kind)
    {
        var tracker = new CommandKeyTracker(new SequentialKeys());

        string first = tracker.KeyFor("a");
        tracker.Record(Error(kind));

        Assert.Equal(first, tracker.PendingKey);
        Assert.Equal(first, tracker.KeyFor("a"));
    }

    [Fact]
    public void KeyFor_ChangedCommandAfterUnknownOutcome_GetsNewKey()
    {
        var tracker = new CommandKeyTracker(new SequentialKeys());

        string first = tracker.KeyFor("a");
        tracker.Record(Error(ApiErrorKind.Connectivity));

        Assert.NotEqual(first, tracker.KeyFor("b"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ApiErrorKind.Validation)]
    [InlineData(ApiErrorKind.Conflict)]
    [InlineData(ApiErrorKind.StaleVersion)]
    [InlineData(ApiErrorKind.Forbidden)]
    public void KeyFor_AfterSuccessOrDefiniteRejection_GetsNewKey(ApiErrorKind? kind)
    {
        var tracker = new CommandKeyTracker(new SequentialKeys());

        string first = tracker.KeyFor("a");
        tracker.Record(kind is { } k ? Error(k) : null);

        Assert.Null(tracker.PendingKey);
        Assert.NotEqual(first, tracker.KeyFor("a"));
    }

    [Fact]
    public void KeyFor_RepeatedBeforeOutcome_ReturnsSameKey()
    {
        var tracker = new CommandKeyTracker(new SequentialKeys());

        Assert.Equal(tracker.KeyFor("a"), tracker.KeyFor("a"));
    }

    [Fact]
    public void Discard_HeldKey_ReleasesIt()
    {
        var tracker = new CommandKeyTracker(new SequentialKeys());
        string first = tracker.KeyFor("a");
        tracker.Record(Error(ApiErrorKind.Connectivity));

        tracker.Discard();

        Assert.Null(tracker.PendingKey);
        Assert.NotEqual(first, tracker.KeyFor("a"));
    }

    [Fact]
    public void KeyFor_BlankSignature_Throws() =>
        Assert.Throws<ArgumentException>(() => new CommandKeyTracker(new SequentialKeys()).KeyFor(" "));

    [Fact]
    public void Record_StaleVersion_SetsStaleAndClearKeepsNothingElse()
    {
        var state = new StaleEditState();

        Assert.True(state.Record(Error(ApiErrorKind.StaleVersion)));
        Assert.True(state.IsStale);

        state.Clear();
        Assert.False(state.IsStale);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ApiErrorKind.Connectivity)]
    [InlineData(ApiErrorKind.Validation)]
    public void Record_SuccessOrOtherFailure_ClearsStale(ApiErrorKind? kind)
    {
        var state = new StaleEditState();
        state.Record(Error(ApiErrorKind.StaleVersion));

        Assert.False(state.Record(kind is { } k ? Error(k) : null));
        Assert.False(state.IsStale);
    }

    private static ApiError Error(ApiErrorKind kind) => new(kind, null, null, "title", null, null);

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }
}
