using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="ScheduleWindowPolicy"/>.</summary>
public sealed class ScheduleWindowPolicyTests
{
    private static readonly DateTimeOffset s_planned = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_tolerance = TimeSpan.FromMinutes(15);

    [Fact]
    public void IsLate_DelayExactlyEqualsTolerance_NotLate()
    {
        Assert.False(ScheduleWindowPolicy.IsLate(s_planned + s_tolerance, s_planned, s_tolerance));
    }

    [Fact]
    public void IsLate_DelayOneSecondBeyondTolerance_Late()
    {
        Assert.True(ScheduleWindowPolicy.IsLate(s_planned + s_tolerance + TimeSpan.FromSeconds(1), s_planned, s_tolerance));
    }

    [Fact]
    public void IsLate_DelayOneTickBeyondTolerance_Late()
    {
        Assert.True(ScheduleWindowPolicy.IsLate(s_planned + s_tolerance + TimeSpan.FromTicks(1), s_planned, s_tolerance));
    }

    [Fact]
    public void IsLate_DelayOneSecondWithinTolerance_NotLate()
    {
        Assert.False(ScheduleWindowPolicy.IsLate(s_planned + s_tolerance - TimeSpan.FromSeconds(1), s_planned, s_tolerance));
    }

    [Fact]
    public void IsLate_BeforePlanned_NotLate()
    {
        Assert.False(ScheduleWindowPolicy.IsLate(s_planned.AddSeconds(-1), s_planned, s_tolerance));
    }

    [Fact]
    public void IsLate_ZeroToleranceExactlyAtPlanned_NotLate()
    {
        Assert.False(ScheduleWindowPolicy.IsLate(s_planned, s_planned, TimeSpan.Zero));
    }

    [Fact]
    public void IsLate_ZeroToleranceOneSecondAfter_Late()
    {
        Assert.True(ScheduleWindowPolicy.IsLate(s_planned.AddSeconds(1), s_planned, TimeSpan.Zero));
    }

    [Fact]
    public void IsLate_NegativeTolerance_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScheduleWindowPolicy.IsLate(s_planned, s_planned, TimeSpan.FromTicks(-1)));
    }
}
