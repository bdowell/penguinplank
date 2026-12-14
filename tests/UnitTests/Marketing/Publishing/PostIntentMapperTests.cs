using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="PostIntentMapper"/> and <see cref="IntentWindow"/>.</summary>
public sealed class PostIntentMapperTests
{
    private static readonly TimeSpan s_second = TimeSpan.FromSeconds(1);
    private static readonly DateTimeOffset s_start = new(2027, 6, 5, 16, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_end = new(2027, 6, 5, 23, 0, 0, TimeSpan.Zero);
    private static readonly EventInstants s_instants = new(s_start, s_end);

    [Theory]
    [InlineData(SocialSourceType.Event, true)]
    [InlineData(SocialSourceType.Product, false)]
    [InlineData(SocialSourceType.Variant, false)]
    [InlineData(SocialSourceType.Batch, false)]
    public void Applies_SourceType_TrueOnlyForEvent(SocialSourceType sourceType, bool expected)
    {
        Assert.Equal(expected, PostIntentMapper.Applies(sourceType));
    }

    [Theory]
    [InlineData(-1, PostIntent.Announcement)]
    [InlineData(0, PostIntent.HappeningNow)]
    [InlineData(1, PostIntent.HappeningNow)]
    public void Suggest_AroundStart_SwitchesAtStartInclusive(int offsetSeconds, PostIntent expected)
    {
        Assert.Equal(expected, PostIntentMapper.Suggest(s_instants, s_start + (s_second * offsetSeconds)));
    }

    [Theory]
    [InlineData(-1, PostIntent.HappeningNow)]
    [InlineData(0, PostIntent.Recap)]
    [InlineData(1, PostIntent.Recap)]
    public void Suggest_AroundEndBoundary_SwitchesAtEndBoundary(int offsetSeconds, PostIntent expected)
    {
        Assert.Equal(expected, PostIntentMapper.Suggest(s_instants, s_end + (s_second * offsetSeconds)));
    }

    [Theory]
    [InlineData(PostIntent.Announcement, -1, true)]
    [InlineData(PostIntent.Announcement, 0, false)]
    [InlineData(PostIntent.Announcement, 1, false)]
    [InlineData(PostIntent.HappeningNow, -1, false)]
    [InlineData(PostIntent.HappeningNow, 0, true)]
    [InlineData(PostIntent.HappeningNow, 1, true)]
    [InlineData(PostIntent.Recap, -1, false)]
    public void Contains_PlannedAroundStart_MatchesWindow(PostIntent intent, int offsetSeconds, bool expected)
    {
        Assert.Equal(expected, IntentWindow.Contains(intent, s_instants, s_start + (s_second * offsetSeconds)));
    }

    [Theory]
    [InlineData(PostIntent.HappeningNow, -1, true)]
    [InlineData(PostIntent.HappeningNow, 0, false)]
    [InlineData(PostIntent.HappeningNow, 1, false)]
    [InlineData(PostIntent.Recap, -1, false)]
    [InlineData(PostIntent.Recap, 0, true)]
    [InlineData(PostIntent.Recap, 1, true)]
    public void Contains_PlannedAroundEndBoundary_MatchesWindow(PostIntent intent, int offsetSeconds, bool expected)
    {
        Assert.Equal(expected, IntentWindow.Contains(intent, s_instants, s_end + (s_second * offsetSeconds)));
    }

    [Fact]
    public void Contains_RecapPlannedYearsAfterEnd_InsideWindow()
    {
        Assert.True(IntentWindow.Contains(PostIntent.Recap, s_instants, s_end.AddYears(3)));
    }

    [Fact]
    public void Constructor_EndNotAfterStart_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new EventInstants(s_start, s_start));
    }
}
