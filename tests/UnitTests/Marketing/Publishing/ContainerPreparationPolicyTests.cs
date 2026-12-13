using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="ContainerPreparationPolicy"/>.</summary>
public sealed class ContainerPreparationPolicyTests
{
    private static readonly DateTimeOffset s_planned = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_lead = TimeSpan.FromMinutes(30);
    private static readonly DateTimeOffset s_windowStart = s_planned - s_lead;

    [Fact]
    public void Evaluate_InstagramOneSecondBeforeWindowStart_NotInWindow()
    {
        Assert.Equal(ContainerPreparation.NotInWindow, Instagram(s_windowStart.AddSeconds(-1), s_lead));
    }

    [Fact]
    public void Evaluate_InstagramExactlyAtWindowStart_Eligible()
    {
        Assert.Equal(ContainerPreparation.Eligible, Instagram(s_windowStart, s_lead));
    }

    [Fact]
    public void Evaluate_InstagramOneSecondBeforePlanned_Eligible()
    {
        Assert.Equal(ContainerPreparation.Eligible, Instagram(s_planned.AddSeconds(-1), s_lead));
    }

    [Fact]
    public void Evaluate_InstagramExactlyAtPlanned_NotInWindow()
    {
        Assert.Equal(ContainerPreparation.NotInWindow, Instagram(s_planned, s_lead));
    }

    [Fact]
    public void Evaluate_InstagramOneSecondAfterPlanned_NotInWindow()
    {
        Assert.Equal(ContainerPreparation.NotInWindow, Instagram(s_planned.AddSeconds(1), s_lead));
    }

    [Fact]
    public void Evaluate_InstagramLeadExactly24Hours_EligibleAtCeiling()
    {
        TimeSpan lead = TimeSpan.FromHours(24);

        Assert.Equal(ContainerPreparation.NotInWindow, Instagram(s_planned - lead - TimeSpan.FromSeconds(1), lead));
        Assert.Equal(ContainerPreparation.Eligible, Instagram(s_planned - lead, lead));
    }

    [Fact]
    public void Evaluate_InstagramLeadLongerThan24Hours_CeilingWins()
    {
        TimeSpan lead = TimeSpan.FromHours(72);
        DateTimeOffset ceiling = s_planned.AddHours(-24);

        Assert.Equal(ContainerPreparation.NotInWindow, Instagram(ceiling.AddSeconds(-1), lead));
        Assert.Equal(ContainerPreparation.Eligible, Instagram(ceiling, lead));
        Assert.Equal(ContainerPreparation.Eligible, Instagram(s_planned.AddSeconds(-1), lead));
    }

    [Fact]
    public void Evaluate_InstagramLeadShorterThanCeiling_CeilingDoesNotWidenWindow()
    {
        Assert.Equal(ContainerPreparation.NotInWindow, Instagram(s_planned.AddHours(-24), s_lead));
    }

    [Fact]
    public void Evaluate_InstagramZeroLead_NeverEligible()
    {
        Assert.Equal(ContainerPreparation.NotInWindow, Instagram(s_planned.AddSeconds(-1), TimeSpan.Zero));
        Assert.Equal(ContainerPreparation.NotInWindow, Instagram(s_planned, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(-86400 - 1)]
    [InlineData(-3600)]
    [InlineData(-1800 - 1)]
    [InlineData(-1800)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3600)]
    public void Evaluate_FacebookAnyInstantAndLead_NotApplicable(int secondsFromPlanned)
    {
        DateTimeOffset now = s_planned.AddSeconds(secondsFromPlanned);

        Assert.Equal(
            ContainerPreparation.NotApplicable,
            ContainerPreparationPolicy.Evaluate(PublishingPlatform.Facebook, s_planned, now, s_lead));
        Assert.Equal(
            ContainerPreparation.NotApplicable,
            ContainerPreparationPolicy.Evaluate(PublishingPlatform.Facebook, s_planned, now, TimeSpan.Zero));
        Assert.Equal(
            ContainerPreparation.NotApplicable,
            ContainerPreparationPolicy.Evaluate(PublishingPlatform.Facebook, s_planned, now, TimeSpan.FromHours(72)));
    }

    [Fact]
    public void Evaluate_NegativeLead_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ContainerPreparationPolicy.Evaluate(PublishingPlatform.Instagram, s_planned, s_planned, TimeSpan.FromTicks(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ContainerPreparationPolicy.Evaluate(PublishingPlatform.Facebook, s_planned, s_planned, TimeSpan.FromTicks(-1)));
    }

    private static ContainerPreparation Instagram(DateTimeOffset now, TimeSpan lead) =>
        ContainerPreparationPolicy.Evaluate(PublishingPlatform.Instagram, s_planned, now, lead);
}
