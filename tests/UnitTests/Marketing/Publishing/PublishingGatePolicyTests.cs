using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="PublishingGatePolicy"/> and the publishing enums.</summary>
public sealed class PublishingGatePolicyTests
{
    [Fact]
    public void Evaluate_DefaultFlags_DeniesPublishing()
    {
        PublishingGateDecision decision = PublishingGatePolicy.Evaluate(default);

        Assert.False(decision.IsAllowed);
    }

    [Fact]
    public void PublishingFlags_Default_BothFlagsFalse()
    {
        var flags = new PublishingFlags();

        Assert.False(flags.PublishingEnabled);
        Assert.False(flags.LiveModeApproved);
    }

    [Fact]
    public void Evaluate_Denied_MessageNamesTheOption()
    {
        PublishingGateDecision decision = PublishingGatePolicy.Evaluate(new PublishingFlags());

        Assert.Equal("SocialPublishing:PublishingEnabled", decision.DisabledOption);
        Assert.Contains("SocialPublishing:PublishingEnabled", decision.Message);
    }

    [Fact]
    public void Evaluate_LiveModeApprovedOnly_DeniesPublishing()
    {
        PublishingGateDecision decision = PublishingGatePolicy.Evaluate(new PublishingFlags(LiveModeApproved: true));

        Assert.False(decision.IsAllowed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Evaluate_PublishingEnabled_Allows(bool liveModeApproved)
    {
        PublishingGateDecision decision = PublishingGatePolicy.Evaluate(new PublishingFlags(true, liveModeApproved));

        Assert.True(decision.IsAllowed);
        Assert.Null(decision.DisabledOption);
        Assert.Null(decision.Message);
    }

    [Fact]
    public void PublishContentType_HasOnlySinglePhoto()
    {
        Assert.Equal([PublishContentType.SinglePhoto], Enum.GetValues<PublishContentType>());
    }

    [Fact]
    public void PublishingEnums_ValuesAreStable()
    {
        Assert.Equal(["Facebook", "Instagram"], Names<PublishingPlatform>());
        Assert.Equal(["Pending", "Approved", "Invalidated", "Withdrawn"], Names<ApprovalState>());
        Assert.Equal(
            ["Scheduled", "Preparing", "Publishing", "Published", "Failed", "PublishingOutcomeUnknown", "Held", "Cancelled"],
            Names<PublishStatus>());
        Assert.Equal(["NotConnected", "Active", "NeedsRenewal", "NeedsAttention"], Names<ConnectionState>());
        Assert.Equal(["Announcement", "HappeningNow", "Recap"], Names<PostIntent>());
        Assert.Equal(5, (int)PublishStatus.PublishingOutcomeUnknown);
        Assert.Equal(2, (int)PostIntent.Recap);
    }

    private static string[] Names<TEnum>()
        where TEnum : struct, Enum
    {
        return Enum.GetValues<TEnum>().Select(v => v.ToString()).ToArray();
    }
}
