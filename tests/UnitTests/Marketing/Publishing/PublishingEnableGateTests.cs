using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="PublishingEnableGate"/>.</summary>
public sealed class PublishingEnableGateTests
{
    private static readonly DateTimeOffset s_confirmed = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly OwnerConfirmations s_all = new(s_confirmed, s_confirmed, s_confirmed);

    [Fact]
    public void Evaluate_AllConfirmationsAndActiveConnection_CanEnable()
    {
        PublishingEnableDecision decision = PublishingEnableGate.Evaluate(s_all, ConnectionState.Active);

        Assert.True(decision.CanEnable);
        Assert.Empty(decision.UnmetConditions);
    }

    [Fact]
    public void Evaluate_NothingConfirmedAndNotConnected_NamesEveryUnmetCondition()
    {
        PublishingEnableDecision decision = PublishingEnableGate.Evaluate(OwnerConfirmations.None, ConnectionState.NotConnected);

        Assert.False(decision.CanEnable);
        Assert.Equal(
            [
                PublishingEnableCondition.InstagramAccountTypeConfirmation,
                PublishingEnableCondition.PageAuthorizationConfirmation,
                PublishingEnableCondition.TwoFactorConfirmation,
                PublishingEnableCondition.ActiveConnection,
            ],
            decision.UnmetConditions);
    }

    [Fact]
    public void Evaluate_DefaultStateOfNewInstallation_CannotEnable()
    {
        Assert.False(PublishingEnableGate.Evaluate(OwnerConfirmations.None, default).CanEnable);
    }

    [Fact]
    public void Evaluate_OnlyInstagramConfirmationMissing_NamesIt()
    {
        PublishingEnableDecision decision = PublishingEnableGate.Evaluate(s_all with { InstagramAccountTypeConfirmedAtUtc = null }, ConnectionState.Active);

        Assert.Equal([PublishingEnableCondition.InstagramAccountTypeConfirmation], decision.UnmetConditions);
    }

    [Fact]
    public void Evaluate_OnlyAuthorizationConfirmationMissing_NamesIt()
    {
        PublishingEnableDecision decision = PublishingEnableGate.Evaluate(s_all with { PageAuthorizationConfirmedAtUtc = null }, ConnectionState.Active);

        Assert.Equal([PublishingEnableCondition.PageAuthorizationConfirmation], decision.UnmetConditions);
    }

    [Fact]
    public void Evaluate_OnlyTwoFactorConfirmationMissing_NamesIt()
    {
        PublishingEnableDecision decision = PublishingEnableGate.Evaluate(s_all with { TwoFactorConfirmedAtUtc = null }, ConnectionState.Active);

        Assert.Equal([PublishingEnableCondition.TwoFactorConfirmation], decision.UnmetConditions);
    }

    [Theory]
    [InlineData(ConnectionState.NotConnected)]
    [InlineData(ConnectionState.NeedsRenewal)]
    [InlineData(ConnectionState.NeedsAttention)]
    public void Evaluate_ConnectionNotActive_NamesActiveConnectionOnly(ConnectionState state)
    {
        PublishingEnableDecision decision = PublishingEnableGate.Evaluate(s_all, state);

        Assert.Equal([PublishingEnableCondition.ActiveConnection], decision.UnmetConditions);
    }

    [Fact]
    public void Evaluate_NullConfirmations_Rejected()
    {
        Assert.Throws<ArgumentNullException>(() => PublishingEnableGate.Evaluate(null!, ConnectionState.Active));
    }
}
