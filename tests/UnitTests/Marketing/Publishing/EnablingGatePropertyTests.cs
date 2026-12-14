using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 31: Enabling publishing requires the Owner confirmations**
/// <para>
/// For any combination of the three Owner confirmations (Instagram account type, Page Publishing Authorization, Page
/// two-factor), <see cref="PublishingEnableGate"/> permits enabling if and only if all three are present and the connection
/// is Active; otherwise it names every missing item. With no confirmations enabling is never permitted, and the Meta app
/// Live mode decision is not an input of the gate.
/// </para>
/// Validates: Requirements 1.6, 20.2
/// </summary>
public sealed class EnablingGatePropertyTests
{
    private const int Iterations = 1000;

    private static readonly long s_minimumTicks = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    private static readonly long s_maximumTicks = new DateTime(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    private static readonly ConnectionState[] s_allStates = Enum.GetValues<ConnectionState>();

    private static readonly Gen<ConnectionState> s_genState = Gen.OneOfConst(s_allStates);

    // Bit 0 = Instagram, bit 1 = Page authorization, bit 2 = two-factor.
    private static readonly Gen<int> s_genMask = Gen.Int[0, 7];

    private static readonly Gen<long> s_genTicks = Gen.Long[s_minimumTicks, s_maximumTicks];

    private static OwnerConfirmations Build(int mask, long instagramTicks, long pageTicks, long twoFactorTicks)
    {
        return new OwnerConfirmations(
            (mask & 1) != 0 ? new DateTimeOffset(instagramTicks, TimeSpan.Zero) : null,
            (mask & 2) != 0 ? new DateTimeOffset(pageTicks, TimeSpan.Zero) : null,
            (mask & 4) != 0 ? new DateTimeOffset(twoFactorTicks, TimeSpan.Zero) : null);
    }

    private static List<PublishingEnableCondition> ExpectedUnmet(int mask, ConnectionState state)
    {
        var expected = new List<PublishingEnableCondition>();
        if ((mask & 1) == 0)
        {
            expected.Add(PublishingEnableCondition.InstagramAccountTypeConfirmation);
        }

        if ((mask & 2) == 0)
        {
            expected.Add(PublishingEnableCondition.PageAuthorizationConfirmation);
        }

        if ((mask & 4) == 0)
        {
            expected.Add(PublishingEnableCondition.TwoFactorConfirmation);
        }

        if (state != ConnectionState.Active)
        {
            expected.Add(PublishingEnableCondition.ActiveConnection);
        }

        return expected;
    }

    private static bool IsSameSet(IReadOnlyList<PublishingEnableCondition> actual, List<PublishingEnableCondition> expected)
    {
        return actual.Count == expected.Count
            && actual.Distinct().Count() == actual.Count
            && expected.All(actual.Contains);
    }

    [Fact]
    public void Evaluate_AnyConfirmationsAndState_EnablesOnlyWhenAllConfirmedAndActive()
    {
        Gen.Select(s_genMask, s_genState, s_genTicks, s_genTicks, s_genTicks).Sample(
            sample =>
            {
                (int mask, ConnectionState state, long first, long second, long third) = sample;

                PublishingEnableDecision decision = PublishingEnableGate.Evaluate(Build(mask, first, second, third), state);

                return decision.CanEnable == (mask == 7 && state == ConnectionState.Active);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_AnyConfirmationsAndState_ListsExactlyTheMissingConditions()
    {
        Gen.Select(s_genMask, s_genState, s_genTicks, s_genTicks, s_genTicks).Sample(
            sample =>
            {
                (int mask, ConnectionState state, long first, long second, long third) = sample;

                PublishingEnableDecision decision = PublishingEnableGate.Evaluate(Build(mask, first, second, third), state);

                return IsSameSet(decision.UnmetConditions, ExpectedUnmet(mask, state))
                    && (decision.UnmetConditions.Count == 0) == decision.CanEnable;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_NoConfirmations_NeverEnablesForAnyConnectionState()
    {
        s_genState.Sample(
            state =>
            {
                PublishingEnableDecision decision = PublishingEnableGate.Evaluate(OwnerConfirmations.None, state);

                return !decision.CanEnable
                    && decision.UnmetConditions.Contains(PublishingEnableCondition.InstagramAccountTypeConfirmation)
                    && decision.UnmetConditions.Contains(PublishingEnableCondition.PageAuthorizationConfirmation)
                    && decision.UnmetConditions.Contains(PublishingEnableCondition.TwoFactorConfirmation);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_ExhaustiveConfirmationAndStateCombinations_EnablesExactlyOneCombination()
    {
        var enabling = new List<(int Mask, ConnectionState State)>();
        foreach (ConnectionState state in s_allStates)
        {
            for (int mask = 0; mask <= 7; mask++)
            {
                OwnerConfirmations confirmations = Build(mask, s_minimumTicks, s_minimumTicks + 1, s_minimumTicks + 2);

                PublishingEnableDecision decision = PublishingEnableGate.Evaluate(confirmations, state);

                Assert.True(IsSameSet(decision.UnmetConditions, ExpectedUnmet(mask, state)), $"mask {mask}, state {state}");
                if (decision.CanEnable)
                {
                    enabling.Add((mask, state));
                }
            }
        }

        Assert.Equal([(7, ConnectionState.Active)], enabling);
    }

    [Fact]
    public void Evaluate_AnyConfirmationDateValue_DoesNotChangeTheOutcome()
    {
        Gen.Select(s_genMask, s_genState, s_genTicks, s_genTicks, s_genTicks).Sample(
            sample =>
            {
                (int mask, ConnectionState state, long first, long second, long third) = sample;

                PublishingEnableDecision actual = PublishingEnableGate.Evaluate(Build(mask, first, second, third), state);
                PublishingEnableDecision reference = PublishingEnableGate.Evaluate(Build(mask, s_minimumTicks, s_minimumTicks, s_minimumTicks), state);

                return actual.CanEnable == reference.CanEnable
                    && actual.UnmetConditions.SequenceEqual(reference.UnmetConditions);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_SameInputs_ReturnsSameDecision()
    {
        Gen.Select(s_genMask, s_genState, s_genTicks, s_genTicks, s_genTicks).Sample(
            sample =>
            {
                (int mask, ConnectionState state, long first, long second, long third) = sample;
                OwnerConfirmations confirmations = Build(mask, first, second, third);

                PublishingEnableDecision one = PublishingEnableGate.Evaluate(confirmations, state);
                PublishingEnableDecision two = PublishingEnableGate.Evaluate(confirmations, state);

                return one.CanEnable == two.CanEnable && one.UnmetConditions.SequenceEqual(two.UnmetConditions);
            },
            iter: Iterations);
    }
}
