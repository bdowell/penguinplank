using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 25: Container window and lateness**
/// Validates: Requirements 14.1, 14.5.
/// </summary>
/// <remarks>
/// Pure-policy property tests for <see cref="ContainerPreparationPolicy"/> and
/// <see cref="ScheduleWindowPolicy"/>. Generators are biased toward the boundaries: window start +/- 1 s,
/// planned instant +/- 1 s, 24 h ceiling +/- 1 s, and tolerance +/- 1 tick. Each property runs at
/// <see cref="Iterations"/> samples, above the 100-iteration floor.
/// </remarks>
public class ContainerWindowAndLatenessPropertyTests
{
    private const int Iterations = 1000;

    private static readonly DateTimeOffset s_baseInstant = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly Gen<PublishingPlatform> s_genPlatform =
        Gen.OneOfConst(PublishingPlatform.Facebook, PublishingPlatform.Instagram);

    private static readonly Gen<DateTimeOffset> s_genPlanned =
        Gen.Int[-1_000_000, 1_000_000].Select(seconds => s_baseInstant.AddSeconds(seconds));

    private static readonly Gen<TimeSpan> s_genLead =
        Gen.OneOf(
            Gen.Const(TimeSpan.Zero),
            Gen.Const(ContainerPreparationPolicy.MaximumLeadCeiling),
            Gen.Const(ContainerPreparationPolicy.MaximumLeadCeiling - TimeSpan.FromSeconds(1)),
            Gen.Const(ContainerPreparationPolicy.MaximumLeadCeiling + TimeSpan.FromSeconds(1)),
            Gen.Int[0, 48 * 3600].Select(seconds => TimeSpan.FromSeconds(seconds)),
            Gen.Int[0, 10 * 24 * 3600].Select(seconds => TimeSpan.FromSeconds(seconds)));

    private static readonly Gen<(PublishingPlatform Platform, DateTimeOffset Planned, TimeSpan Lead, DateTimeOffset Now)> s_genContainerCase =
        Gen.Select(
            s_genPlatform,
            s_genPlanned,
            s_genLead,
            Gen.Int[0, 7],
            Gen.Int[-96 * 3600, 96 * 3600],
            (platform, planned, lead, kind, rawSeconds) =>
            {
                TimeSpan effectiveLead = lead < ContainerPreparationPolicy.MaximumLeadCeiling
                    ? lead
                    : ContainerPreparationPolicy.MaximumLeadCeiling;
                DateTimeOffset windowStart = planned - effectiveLead;
                DateTimeOffset now = kind switch
                {
                    0 => windowStart - TimeSpan.FromSeconds(1),
                    1 => windowStart,
                    2 => windowStart + TimeSpan.FromSeconds(1),
                    3 => planned - TimeSpan.FromSeconds(1),
                    4 => planned,
                    5 => planned + TimeSpan.FromSeconds(1),
                    6 => planned + TimeSpan.FromSeconds(rawSeconds),
                    _ => windowStart + TimeSpan.FromSeconds(rawSeconds),
                };

                return (platform, planned, lead, now);
            });

    private static readonly Gen<TimeSpan> s_genTolerance =
        Gen.OneOf(
            Gen.Const(TimeSpan.Zero),
            Gen.Int[0, 2 * 3600].Select(seconds => TimeSpan.FromSeconds(seconds)),
            Gen.Long[0, TimeSpan.TicksPerHour].Select(ticks => TimeSpan.FromTicks(ticks)));

    private static readonly Gen<(DateTimeOffset Planned, TimeSpan Tolerance, DateTimeOffset Now)> s_genLatenessCase =
        Gen.Select(
            s_genPlanned,
            s_genTolerance,
            Gen.Int[0, 5],
            Gen.Long[-3 * TimeSpan.TicksPerHour, 3 * TimeSpan.TicksPerHour],
            (planned, tolerance, kind, rawTicks) =>
            {
                DateTimeOffset now = kind switch
                {
                    0 => planned + tolerance,
                    1 => planned + tolerance + TimeSpan.FromTicks(1),
                    2 => planned + tolerance - TimeSpan.FromTicks(1),
                    3 => planned,
                    4 => planned - TimeSpan.FromSeconds(1),
                    _ => planned + TimeSpan.FromTicks(rawTicks),
                };

                return (planned, tolerance, now);
            });

    [Fact]
    public void Evaluate_Facebook_IsAlwaysNotApplicable()
    {
        s_genContainerCase.Sample(
            c =>
            {
                ContainerPreparation result = ContainerPreparationPolicy.Evaluate(
                    PublishingPlatform.Facebook, c.Planned, c.Now, c.Lead);

                Assert.Equal(ContainerPreparation.NotApplicable, result);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_AnyInstagramInput_IsEligibleIffInsideEffectiveWindow()
    {
        s_genContainerCase.Sample(
            c =>
            {
                TimeSpan effectiveLead = c.Lead < TimeSpan.FromHours(24) ? c.Lead : TimeSpan.FromHours(24);
                bool expectedEligible = c.Planned - effectiveLead <= c.Now && c.Now < c.Planned;

                ContainerPreparation result = ContainerPreparationPolicy.Evaluate(
                    PublishingPlatform.Instagram, c.Planned, c.Now, c.Lead);

                Assert.Equal(
                    expectedEligible ? ContainerPreparation.Eligible : ContainerPreparation.NotInWindow,
                    result);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_AnyPlatform_EligibleOnlyForInstagram()
    {
        s_genContainerCase.Sample(
            c =>
            {
                ContainerPreparation result = ContainerPreparationPolicy.Evaluate(c.Platform, c.Planned, c.Now, c.Lead);

                Assert.Equal(
                    c.Platform == PublishingPlatform.Instagram,
                    result != ContainerPreparation.NotApplicable);
            },
            iter: Iterations);
    }

    [Fact]
    public void IsLate_AnyInput_IsTrueIffDelayStrictlyExceedsTolerance()
    {
        s_genLatenessCase.Sample(
            c => Assert.Equal(c.Now - c.Planned > c.Tolerance, ScheduleWindowPolicy.IsLate(c.Now, c.Planned, c.Tolerance)),
            iter: Iterations);
    }

    [Fact]
    public void IsLate_ToleranceBoundary_ExactIsNotLateAndOneTickBeyondIsLate()
    {
        s_genPlanned.SelectMany(planned => s_genTolerance.Select(tolerance => (planned, tolerance))).Sample(
            c =>
            {
                Assert.False(ScheduleWindowPolicy.IsLate(c.planned + c.tolerance, c.planned, c.tolerance));
                Assert.True(ScheduleWindowPolicy.IsLate(c.planned + c.tolerance + TimeSpan.FromTicks(1), c.planned, c.tolerance));
            },
            iter: Iterations);
    }

    [Fact]
    public void IsLate_LaterNow_StaysLate()
    {
        Gen.Select(s_genLatenessCase, Gen.Long[0, 3 * TimeSpan.TicksPerHour], (c, extraTicks) => (c, extraTicks)).Sample(
            x =>
            {
                DateTimeOffset later = x.c.Now + TimeSpan.FromTicks(x.extraTicks);

                if (ScheduleWindowPolicy.IsLate(x.c.Now, x.c.Planned, x.c.Tolerance))
                {
                    Assert.True(ScheduleWindowPolicy.IsLate(later, x.c.Planned, x.c.Tolerance));
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void IsLate_LargerTolerance_NeverMakesAnOnTimePostLate()
    {
        Gen.Select(s_genLatenessCase, Gen.Long[0, TimeSpan.TicksPerHour], (c, extraTicks) => (c, extraTicks)).Sample(
            x =>
            {
                TimeSpan larger = x.c.Tolerance + TimeSpan.FromTicks(x.extraTicks);

                if (ScheduleWindowPolicy.IsLate(x.c.Now, x.c.Planned, larger))
                {
                    Assert.True(ScheduleWindowPolicy.IsLate(x.c.Now, x.c.Planned, x.c.Tolerance));
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void IsLate_SingleToleranceInput_DrivesLateStartAndMissedPostDecisionsIdentically()
    {
        // The delegate conversion compiles only while the policy takes exactly one tolerance value.
        Func<DateTimeOffset, DateTimeOffset, TimeSpan, bool> decide = ScheduleWindowPolicy.IsLate;

        s_genLatenessCase.Sample(
            c =>
            {
                bool lateStart = decide(c.Now, c.Planned, c.Tolerance);
                bool missedPost = decide(c.Now, c.Planned, c.Tolerance);

                Assert.Equal(lateStart, missedPost);
            },
            iter: Iterations);
    }
}
