using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 37: Publication eligibility starts at the planned instant**
/// <para>
/// For any platform, planned instant, current time and container preparation window,
/// <see cref="PublicationEligibilityPolicy"/> is Eligible if and only if the current time is at or after the planned
/// instant, and container preparation never makes a post eligible early.
/// </para>
/// Validates: Requirements 26.1, 26.2, 26.6
/// </summary>
public sealed class PublicationEligibilityPropertyTests
{
    private const int Iterations = 1000;

    private static readonly long s_minimumPlannedTicks = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    private static readonly long s_maximumPlannedTicks = new DateTime(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    private static readonly Gen<long> s_genPlannedTicks = Gen.Long[s_minimumPlannedTicks, s_maximumPlannedTicks];

    // Boundary offsets (0, +/-1 s, +/-1 tick) are sampled often next to broad offsets of up to three days.
    private static readonly Gen<long> s_genOffsetTicks = Gen.Frequency(
        (3, Gen.OneOfConst(
            0L,
            TimeSpan.TicksPerSecond,
            -TimeSpan.TicksPerSecond,
            1L,
            -1L)),
        (2, Gen.Long[-3 * TimeSpan.TicksPerDay, 3 * TimeSpan.TicksPerDay]));

    // Lead windows reach beyond the 24-hour ceiling, and zero is included.
    private static readonly Gen<long> s_genLeadTicks = Gen.Frequency(
        (1, Gen.Const(0L)),
        (4, Gen.Long[0L, 48 * TimeSpan.TicksPerHour]));

    private static readonly Gen<long> s_genShiftTicks = Gen.Long[-1000 * TimeSpan.TicksPerDay, 1000 * TimeSpan.TicksPerDay];

    private static readonly Gen<PublishingPlatform> s_genPlatform = Gen.OneOfConst(
        PublishingPlatform.Facebook,
        PublishingPlatform.Instagram);

    private static DateTimeOffset Utc(long ticks) => new(ticks, TimeSpan.Zero);

    [Fact]
    public void Evaluate_AnyInputs_EligibleExactlyWhenNowIsAtOrAfterPlanned()
    {
        Gen.Select(s_genPlannedTicks, s_genOffsetTicks).Sample(
            sample =>
            {
                (long plannedTicks, long offsetTicks) = sample;
                DateTimeOffset planned = Utc(plannedTicks);
                DateTimeOffset now = Utc(plannedTicks + offsetTicks);

                PublicationEligibility result = PublicationEligibilityPolicy.Evaluate(planned, now);

                PublicationEligibility expected = now >= planned
                    ? PublicationEligibility.Eligible
                    : PublicationEligibility.NotYetDue;
                return result == expected && (result == PublicationEligibility.Eligible) == (offsetTicks >= 0);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_AnyPlatformAndContainerWindow_IsIndependentOfBothAndNeverEarly()
    {
        Gen.Select(s_genPlannedTicks, s_genOffsetTicks, s_genPlatform, s_genLeadTicks).Sample(
            sample =>
            {
                (long plannedTicks, long offsetTicks, PublishingPlatform platform, long leadTicks) = sample;
                DateTimeOffset planned = Utc(plannedTicks);
                DateTimeOffset now = Utc(plannedTicks + offsetTicks);
                PublicationEligibility expected = offsetTicks >= 0
                    ? PublicationEligibility.Eligible
                    : PublicationEligibility.NotYetDue;

                ContainerPreparation preparation = ContainerPreparationPolicy.Evaluate(
                    platform, planned, now, TimeSpan.FromTicks(leadTicks));
                PublicationEligibility result = PublicationEligibilityPolicy.Evaluate(planned, now);

                // The policy takes no platform or window input, so the same result holds for every platform and window;
                // a preparation-eligible result (Instagram only, strictly before planned) never makes a post due.
                bool preparationNeverMakesDue = preparation != ContainerPreparation.Eligible
                    || result == PublicationEligibility.NotYetDue;
                bool facebookNotPrepared = platform != PublishingPlatform.Facebook
                    || preparation == ContainerPreparation.NotApplicable;
                return result == expected && preparationNeverMakesDue && facebookNotPrepared;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_ShiftingBothInstantsByTheSameDelta_PreservesTheResult()
    {
        Gen.Select(s_genPlannedTicks, s_genOffsetTicks, s_genShiftTicks).Sample(
            sample =>
            {
                (long plannedTicks, long offsetTicks, long shiftTicks) = sample;
                DateTimeOffset planned = Utc(plannedTicks);
                DateTimeOffset now = Utc(plannedTicks + offsetTicks);
                DateTimeOffset shiftedPlanned = Utc(plannedTicks + shiftTicks);
                DateTimeOffset shiftedNow = Utc(plannedTicks + offsetTicks + shiftTicks);

                return PublicationEligibilityPolicy.Evaluate(planned, now)
                    == PublicationEligibilityPolicy.Evaluate(shiftedPlanned, shiftedNow);
            },
            iter: Iterations);
    }
}
