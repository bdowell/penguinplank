using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 27: Quota evaluation uses the platform's numbers**
/// <para>
/// For any quota_usage and quota_total, the policy returns Exhausted if and only if usage is at least total, and returns
/// Available with the exact remaining count otherwise, with the same logic for a total of 50, 100 or any other value.
/// </para>
/// Validates: Requirements 16.1, 16.2
/// </summary>
public sealed class QuotaEvaluationPropertyTests
{
    private const int Iterations = 1000;

    private static readonly Gen<DateTimeOffset> s_genReset = Gen.Long[0L, DateTimeOffset.MaxValue.Ticks]
        .Select(ticks => new DateTimeOffset(ticks, TimeSpan.Zero));

    // Non-negative values: small (boundary-dense), around 50 and 100, extremes and arbitrary.
    private static readonly Gen<int> s_genNonNegative = Gen.OneOf(
        Gen.Int[0, 5],
        Gen.Int[0, 210],
        Gen.Int[45, 55],
        Gen.Int[95, 105],
        Gen.Int[int.MaxValue - 3, int.MaxValue],
        Gen.Int[0, int.MaxValue]);

    private static readonly Gen<int> s_genNegative = Gen.OneOf(
        Gen.Int[-5, -1],
        Gen.Int[int.MinValue, int.MinValue + 3],
        Gen.Int[int.MinValue, -1]);

    private static readonly Gen<int> s_genBaseTotal = Gen.OneOf(
        Gen.Const(49),
        Gen.Const(50),
        Gen.Const(51),
        Gen.Const(99),
        Gen.Const(100),
        Gen.Const(101),
        s_genNonNegative);

    [Fact]
    public void Evaluate_NonNegativeReadings_AvailableExactlyWhenUsageBelowTotalWithExactRemaining()
    {
        Gen.Select(s_genNonNegative, s_genNonNegative, s_genReset).Sample(
            sample =>
            {
                (int usage, int total, DateTimeOffset reset) = sample;

                PublishQuotaDecision decision = PublishQuotaPolicy.Evaluate(usage, total, reset);

                return usage < total
                    ? decision.Outcome == PublishQuotaOutcome.Available
                        && decision.IsAvailable
                        && decision.Remaining == total - usage
                        && decision.ResetsAtUtc is null
                    : decision.Outcome == PublishQuotaOutcome.Exhausted
                        && !decision.IsAvailable
                        && decision.Remaining == 0
                        && decision.ResetsAtUtc == reset;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_AnyTotalIncludingFiftyAndHundred_ResultDependsOnlyOnDifferenceBetweenTotalAndUsage()
    {
        Gen.Select(s_genBaseTotal, Gen.Int[-60, 60], s_genReset).Sample(
            sample =>
            {
                (int total, int offset, DateTimeOffset reset) = sample;
                int usage = (int)Math.Clamp((long)total - offset, 0L, int.MaxValue);
                long gap = (long)total - usage;

                PublishQuotaDecision decision = PublishQuotaPolicy.Evaluate(usage, total, reset);

                return gap > 0
                    ? decision.Outcome == PublishQuotaOutcome.Available && decision.Remaining == gap
                    : decision.Outcome == PublishQuotaOutcome.Exhausted && decision.ResetsAtUtc == reset;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_UsageAtOrAboveTotal_IsExhaustedCarryingSuppliedReset()
    {
        Gen.Select(s_genNonNegative, Gen.Int[0, int.MaxValue], s_genReset).Sample(
            sample =>
            {
                (int total, int extra, DateTimeOffset reset) = sample;
                int usage = (int)Math.Min((long)total + extra, int.MaxValue);

                PublishQuotaDecision decision = PublishQuotaPolicy.Evaluate(usage, total, reset);

                return decision.Outcome == PublishQuotaOutcome.Exhausted && decision.ResetsAtUtc == reset;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_NegativeUsageOrTotal_IsUnreadableAndNeverAvailable()
    {
        Gen<(int Usage, int Total)> readings = Gen.OneOf(
            Gen.Select(s_genNegative, Gen.Int, (usage, total) => (usage, total)),
            Gen.Select(Gen.Int, s_genNegative, (usage, total) => (usage, total)),
            Gen.Select(s_genNegative, s_genNegative, (usage, total) => (usage, total)));

        Gen.Select(readings, s_genReset).Sample(
            sample =>
            {
                ((int usage, int total), DateTimeOffset reset) = sample;

                PublishQuotaDecision decision = PublishQuotaPolicy.Evaluate(usage, total, reset);

                return decision.Outcome == PublishQuotaOutcome.Unreadable
                    && !decision.IsAvailable
                    && decision.Remaining == 0
                    && decision.ResetsAtUtc is null;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_IncreasingUsage_NeverTurnsExhaustedIntoAvailable()
    {
        Gen.Select(s_genNonNegative, s_genNonNegative, s_genNonNegative, s_genReset).Sample(
            sample =>
            {
                (int usageA, int usageB, int total, DateTimeOffset reset) = sample;
                int lower = Math.Min(usageA, usageB);
                int higher = Math.Max(usageA, usageB);

                PublishQuotaDecision before = PublishQuotaPolicy.Evaluate(lower, total, reset);
                PublishQuotaDecision after = PublishQuotaPolicy.Evaluate(higher, total, reset);

                return before.Outcome != PublishQuotaOutcome.Exhausted || after.Outcome == PublishQuotaOutcome.Exhausted;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_ExtremeValues_DoNotOverflowOrThrow()
    {
        DateTimeOffset reset = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        int[] extremes = [0, 1, int.MaxValue - 1, int.MaxValue, -1, int.MinValue];

        foreach (int usage in extremes)
        {
            foreach (int total in extremes)
            {
                PublishQuotaDecision decision = PublishQuotaPolicy.Evaluate(usage, total, reset);

                if (usage < 0 || total < 0)
                {
                    Assert.Equal(PublishQuotaOutcome.Unreadable, decision.Outcome);
                }
                else if (usage < total)
                {
                    Assert.Equal(PublishQuotaOutcome.Available, decision.Outcome);
                    Assert.Equal(total - usage, decision.Remaining);
                }
                else
                {
                    Assert.Equal(PublishQuotaOutcome.Exhausted, decision.Outcome);
                }
            }
        }

        Gen.Select(Gen.Int, Gen.Int, s_genReset).Sample(
            sample =>
            {
                (int usage, int total, DateTimeOffset resetAt) = sample;
                _ = PublishQuotaPolicy.Evaluate(usage, total, resetAt);
                return true;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_SameInputsTwice_ReturnsEqualDecisions()
    {
        Gen.Select(Gen.Int, Gen.Int, s_genReset).Sample(
            sample =>
            {
                (int usage, int total, DateTimeOffset reset) = sample;

                return PublishQuotaPolicy.Evaluate(usage, total, reset) == PublishQuotaPolicy.Evaluate(usage, total, reset);
            },
            iter: Iterations);
    }
}
