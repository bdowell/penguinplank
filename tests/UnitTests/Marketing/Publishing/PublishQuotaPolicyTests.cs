using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="PublishQuotaPolicy"/>. The totals are test inputs, not policy constants.</summary>
public sealed class PublishQuotaPolicyTests
{
    private static readonly DateTimeOffset s_resets = new(2026, 6, 2, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, 50, 50)]
    [InlineData(49, 50, 1)]
    [InlineData(0, 100, 100)]
    [InlineData(99, 100, 1)]
    [InlineData(3, 7, 4)]
    public void Evaluate_UsageBelowTotal_AvailableWithRemaining(int usage, int total, int remaining)
    {
        PublishQuotaDecision decision = PublishQuotaPolicy.Evaluate(usage, total, s_resets);

        Assert.Equal(PublishQuotaOutcome.Available, decision.Outcome);
        Assert.True(decision.IsAvailable);
        Assert.Equal(remaining, decision.Remaining);
        Assert.Null(decision.ResetsAtUtc);
    }

    [Theory]
    [InlineData(50, 50)]
    [InlineData(100, 100)]
    [InlineData(51, 50)]
    [InlineData(0, 0)]
    public void Evaluate_UsageReachedOrPassedTotal_ExhaustedWithResetTime(int usage, int total)
    {
        PublishQuotaDecision decision = PublishQuotaPolicy.Evaluate(usage, total, s_resets);

        Assert.Equal(PublishQuotaOutcome.Exhausted, decision.Outcome);
        Assert.False(decision.IsAvailable);
        Assert.Equal(0, decision.Remaining);
        Assert.Equal(s_resets, decision.ResetsAtUtc);
    }

    [Theory]
    [InlineData(-1, 50)]
    [InlineData(0, -1)]
    [InlineData(-5, -5)]
    [InlineData(int.MinValue, int.MaxValue)]
    public void Evaluate_NegativeReading_UnreadableAndNotAvailable(int usage, int total)
    {
        PublishQuotaDecision decision = PublishQuotaPolicy.Evaluate(usage, total, s_resets);

        Assert.Equal(PublishQuotaOutcome.Unreadable, decision.Outcome);
        Assert.False(decision.IsAvailable);
        Assert.Equal(0, decision.Remaining);
    }

    [Fact]
    public void Evaluate_ExtremeValues_NoOverflow()
    {
        PublishQuotaDecision decision = PublishQuotaPolicy.Evaluate(0, int.MaxValue, s_resets);

        Assert.Equal(int.MaxValue, decision.Remaining);
    }
}
