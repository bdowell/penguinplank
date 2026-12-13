using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="PublicationEligibilityPolicy"/>.</summary>
public sealed class PublicationEligibilityPolicyTests
{
    private static readonly DateTimeOffset s_planned = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Evaluate_OneSecondBeforePlanned_NotYetDue()
    {
        Assert.Equal(PublicationEligibility.NotYetDue, PublicationEligibilityPolicy.Evaluate(s_planned, s_planned.AddSeconds(-1)));
    }

    [Fact]
    public void Evaluate_ExactlyAtPlanned_Eligible()
    {
        Assert.Equal(PublicationEligibility.Eligible, PublicationEligibilityPolicy.Evaluate(s_planned, s_planned));
    }

    [Fact]
    public void Evaluate_OneSecondAfterPlanned_Eligible()
    {
        Assert.Equal(PublicationEligibility.Eligible, PublicationEligibilityPolicy.Evaluate(s_planned, s_planned.AddSeconds(1)));
    }

    [Theory]
    [InlineData(PublishingPlatform.Facebook)]
    [InlineData(PublishingPlatform.Instagram)]
    public void Evaluate_BothPlatformsAroundPlanned_SameResultForBoth(PublishingPlatform platform)
    {
        // The policy takes no platform, so the answer is the same for both. The platform only picks the scenario label.
        Assert.Equal(PublicationEligibility.NotYetDue, PublicationEligibilityPolicy.Evaluate(s_planned, s_planned.AddSeconds(-1)));
        Assert.Equal(PublicationEligibility.Eligible, PublicationEligibilityPolicy.Evaluate(s_planned, s_planned));
        Assert.Equal(PublicationEligibility.Eligible, PublicationEligibilityPolicy.Evaluate(s_planned, s_planned.AddSeconds(1)));
        Assert.True(Enum.IsDefined(platform));
    }

    [Fact]
    public void Evaluate_InsideContainerWindow_StillNotYetDue()
    {
        DateTimeOffset insideWindow = s_planned.AddMinutes(-10);

        Assert.Equal(
            ContainerPreparation.Eligible,
            ContainerPreparationPolicy.Evaluate(PublishingPlatform.Instagram, s_planned, insideWindow, TimeSpan.FromMinutes(30)));
        Assert.Equal(PublicationEligibility.NotYetDue, PublicationEligibilityPolicy.Evaluate(s_planned, insideWindow));
    }

    [Fact]
    public void Evaluate_UtcAndOffsetRepresentationsOfSameInstant_Eligible()
    {
        DateTimeOffset nowWithOffset = new(2026, 6, 1, 5, 0, 0, TimeSpan.FromHours(-7));

        Assert.Equal(PublicationEligibility.Eligible, PublicationEligibilityPolicy.Evaluate(s_planned, nowWithOffset));
    }
}
