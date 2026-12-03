using CsCheck;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Property 26 (requirement 6.2): an Event's date range is accepted if and only if the end is not earlier than the
/// start, the setup time (when supplied) is not later than the start, and the load-out time (when supplied) is not
/// earlier than the end. The reference model below restates the rule independently of the policy.
/// </summary>
public class EventDateRangePropertyTests
{
    private const int Iterations = 1000;
    private const string ZoneId = "America/Los_Angeles";

    // Small minute offsets make equal instants (the boundary the rule allows) common in the sample.
    private static readonly Gen<int> s_genMinute = Gen.Int[0, 6];
    private static readonly Gen<int?> s_genOptionalMinute = Gen.Frequency(
        (1, Gen.Const(() => (int?)null)),
        (3, s_genMinute.Select(minute => (int?)minute)));

    private static readonly DateTime s_baseLocalTime = new(2026, 7, 11, 9, 0, 0, DateTimeKind.Unspecified);

    private static bool ExpectedAccepted(DateTimeOffset start, DateTimeOffset end, DateTimeOffset? setup, DateTimeOffset? loadOut) =>
        end >= start
        && (setup is null || setup <= start)
        && (loadOut is null || loadOut >= end);

    [Fact]
    public void Validate_AnyCombinationOfInstants_AcceptsExactlyWhenTheOrderingRuleHolds()
    {
        DateTimeOffset origin = new(2026, 7, 11, 16, 0, 0, TimeSpan.Zero);
        Gen.Select(s_genMinute, s_genMinute, s_genOptionalMinute, s_genOptionalMinute).Sample(
            sample =>
            {
                (int startMinute, int endMinute, int? setupMinute, int? loadOutMinute) = sample;
                DateTimeOffset start = origin.AddMinutes(startMinute);
                DateTimeOffset end = origin.AddMinutes(endMinute);
                DateTimeOffset? setup = setupMinute is int s ? origin.AddMinutes(s) : null;
                DateTimeOffset? loadOut = loadOutMinute is int l ? origin.AddMinutes(l) : null;

                Result result = EventDateRangePolicy.Validate(start, end, setup, loadOut);

                bool expected = ExpectedAccepted(start, end, setup, loadOut);
                return result.IsSuccess == expected
                    && (expected || result.Error.Code == ErrorCode.Validation);
            },
            iter: Iterations);
    }

    [Fact]
    public void Resolve_AnyLocalTimes_AcceptsExactlyWhenTheStoredInstantsAreOrdered()
    {
        Gen.Select(s_genMinute, s_genMinute, s_genOptionalMinute, s_genOptionalMinute).Sample(
            sample =>
            {
                (int startMinute, int endMinute, int? setupMinute, int? loadOutMinute) = sample;
                DateTime start = s_baseLocalTime.AddMinutes(startMinute);
                DateTime end = s_baseLocalTime.AddMinutes(endMinute);
                DateTime? setup = setupMinute is int s ? s_baseLocalTime.AddMinutes(s) : null;
                DateTime? loadOut = loadOutMinute is int l ? s_baseLocalTime.AddMinutes(l) : null;
                var draft = new EventDetailsDraft(
                    "Summer Market", "Pier 39", null, ZoneId, start, end, setup, loadOut, null, null, null, null, null, null);

                Result<EventDetails> result = EventDetailsPolicy.Resolve(draft);

                bool expected = start <= end
                    && (setup is null || setup <= start)
                    && (loadOut is null || loadOut >= end);
                return result.IsSuccess == expected
                    && (expected || result.Error.Code == ErrorCode.Validation);
            },
            iter: Iterations);
    }
}
