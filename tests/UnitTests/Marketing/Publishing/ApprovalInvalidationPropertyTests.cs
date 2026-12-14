using CsCheck;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 20: Invalidation follows the fingerprint**
/// <para>
/// For any approved fingerprint and current fingerprint, <see cref="ApprovalInvalidationPolicy"/> keeps Approved when
/// they are equal, returns Invalidated with the trigger of the first differing field when they differ (fact-based
/// triggers equal the ones derived from <see cref="SocialFactsComparer"/>), returns the state unchanged when the
/// approval is not Approved, and never returns an Invalidated approval to Approved.
/// </para>
/// Validates: Requirements 13.1, 13.2, 13.3, 13.4, 13.5, 13.7, 13.8, 13.9
/// </summary>
public sealed class ApprovalInvalidationPropertyTests
{
    private const int Iterations = 1000;
    private const int MutationCount = 18;

    private static readonly DateTime s_day = new(2027, 6, 5, 8, 0, 0);

    private static readonly Gen<string?> s_genText = Gen.OneOfConst<string?>(null, string.Empty, " ", "a", " a ", "b");

    private static readonly Gen<DateTime?> s_genDate = Gen.OneOfConst<DateTime?>(
        null,
        s_day,
        s_day.AddHours(1),
        s_day.AddDays(1));

    private static readonly Gen<AvailabilityState?> s_genAvailability = Gen.OneOfConst<AvailabilityState?>(
        null,
        AvailabilityState.Available,
        AvailabilityState.OutOfStock);

    private static readonly Gen<SocialPublicFacts> s_genFacts = Gen.Select(
        Gen.Select(s_genText, s_genDate, s_genDate, s_genText, s_genText),
        Gen.Select(s_genText, s_genText, s_genText, s_genText, s_genAvailability))
        .Select(parts => new SocialPublicFacts(
            parts.Item1.Item1,
            parts.Item1.Item2,
            parts.Item1.Item3,
            parts.Item1.Item4,
            parts.Item1.Item5,
            parts.Item2.Item1,
            parts.Item2.Item2,
            parts.Item2.Item3,
            parts.Item2.Item4,
            parts.Item2.Item5));

    private static readonly Gen<IReadOnlyList<FingerprintPhoto>> s_genPhotos = Gen.OneOf(
        Gen.Const<IReadOnlyList<FingerprintPhoto>>([]),
        Gen.Select(Gen.OneOfConst("p1", "p2"), Gen.OneOfConst("c1", "c2"))
            .Select<(string, string), IReadOnlyList<FingerprintPhoto>>(photo => [new FingerprintPhoto(photo.Item1, photo.Item2)]),
        Gen.Const<IReadOnlyList<FingerprintPhoto>>([new FingerprintPhoto("p1", "c1"), new FingerprintPhoto("p2", "c2")]),
        Gen.Const<IReadOnlyList<FingerprintPhoto>>([new FingerprintPhoto("p2", "c2"), new FingerprintPhoto("p1", "c1")]));

    private static readonly Gen<DateTimeOffset> s_genPlanned = Gen.OneOfConst(
        new DateTimeOffset(2027, 6, 1, 17, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2027, 6, 1, 17, 1, 0, TimeSpan.Zero));

    private static readonly Gen<InvalidationFingerprint> s_genFingerprint = Gen.Select(
        Gen.OneOfConst("x", "y"),
        s_genPhotos,
        s_genPlanned,
        Gen.OneOfConst(PublishingPlatform.Facebook, PublishingPlatform.Instagram),
        s_genFacts,
        Gen.Frequency((4, Gen.Const(true)), (1, Gen.Const(false))))
        .Select(parts => new InvalidationFingerprint(parts.Item1, parts.Item2, parts.Item3, parts.Item4, parts.Item5, parts.Item6));

    private static readonly Gen<ApprovalState> s_genNotApprovedState = Gen.OneOfConst(
        ApprovalState.Pending,
        ApprovalState.Invalidated,
        ApprovalState.Withdrawn);

    [Fact]
    public void Evaluate_ApprovedAndEqualFingerprints_StaysApprovedWithoutTriggers()
    {
        s_genFingerprint.Sample(
            generated =>
            {
                InvalidationFingerprint approved = generated with { SourceExists = true };
                InvalidationFingerprint current = approved with { Photos = [.. approved.Photos] };

                ApprovalInvalidationResult result = ApprovalInvalidationPolicy.Evaluate(ApprovalState.Approved, approved, current);

                return result.State == ApprovalState.Approved
                    && result.Triggers.Count == 0
                    && result.Trigger is null
                    && !result.IsNewlyInvalidated;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_ApprovedAndOneFieldChanged_InvalidatesWithThatFieldsTrigger()
    {
        Gen.Select(s_genFingerprint, Gen.Int[0, MutationCount - 1]).Sample(
            sample =>
            {
                (InvalidationFingerprint generated, int mutation) = sample;
                InvalidationFingerprint approved = generated with { SourceExists = true };
                (InvalidationFingerprint current, InvalidationTrigger expected) = Mutate(approved, mutation);

                ApprovalInvalidationResult result = ApprovalInvalidationPolicy.Evaluate(ApprovalState.Approved, approved, current);

                return result.State == ApprovalState.Invalidated
                    && result.IsNewlyInvalidated
                    && result.Trigger == expected
                    && result.Triggers.SequenceEqual([expected]);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_ApprovedAndAnyTwoFingerprints_ReportsTheFirstDifferingFieldAndFactTriggersFromTheComparer()
    {
        Gen.Select(s_genFingerprint, s_genFingerprint).Sample(
            sample =>
            {
                (InvalidationFingerprint approved, InvalidationFingerprint current) = sample;
                List<InvalidationTrigger> expected = ExpectedTriggers(approved, current);

                ApprovalInvalidationResult result = ApprovalInvalidationPolicy.Evaluate(ApprovalState.Approved, approved, current);

                ApprovalState expectedState = expected.Count == 0 ? ApprovalState.Approved : ApprovalState.Invalidated;
                return result.State == expectedState
                    && result.Triggers.SequenceEqual(expected)
                    && result.Trigger == (expected.Count == 0 ? null : expected[0])
                    && result.IsNewlyInvalidated == (expected.Count > 0);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_StateNotApproved_ReturnsStateUnchangedWithoutTriggers()
    {
        Gen.Select(s_genNotApprovedState, s_genFingerprint, s_genFingerprint).Sample(
            sample =>
            {
                (ApprovalState state, InvalidationFingerprint approved, InvalidationFingerprint current) = sample;

                ApprovalInvalidationResult result = ApprovalInvalidationPolicy.Evaluate(state, approved, current);

                return result.State == state && result.Triggers.Count == 0 && !result.IsNewlyInvalidated;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_InvalidatedApproval_NeverReturnsToApproved()
    {
        Gen.Select(s_genFingerprint, s_genFingerprint).Sample(
            sample =>
            {
                (InvalidationFingerprint approved, InvalidationFingerprint current) = sample;

                ApprovalInvalidationResult invalidated = ApprovalInvalidationPolicy.Evaluate(ApprovalState.Invalidated, approved, current);
                ApprovalInvalidationResult identical = ApprovalInvalidationPolicy.Evaluate(ApprovalState.Invalidated, approved, approved);

                return invalidated.State == ApprovalState.Invalidated && identical.State == ApprovalState.Invalidated;
            },
            iter: Iterations);
    }

    // The first differing field wins: source missing, caption, photos, planned date, channel, then the facts in
    // the comparer's order. Fact triggers are derived from the comparer's warning codes.
    private static List<InvalidationTrigger> ExpectedTriggers(InvalidationFingerprint approved, InvalidationFingerprint current)
    {
        List<InvalidationTrigger> expected = [];
        if (!current.SourceExists)
        {
            expected.Add(InvalidationTrigger.SourceMissing);
        }

        if (!string.Equals(approved.Caption, current.Caption, StringComparison.Ordinal))
        {
            expected.Add(InvalidationTrigger.CaptionEdited);
        }

        if (!approved.Photos.SequenceEqual(current.Photos))
        {
            expected.Add(InvalidationTrigger.PhotosChanged);
        }

        if (approved.PlannedAtUtc != current.PlannedAtUtc)
        {
            expected.Add(InvalidationTrigger.PlannedDateChanged);
        }

        if (approved.Platform != current.Platform)
        {
            expected.Add(InvalidationTrigger.ChannelChanged);
        }

        foreach (SocialWarning warning in SocialFactsComparer.Compare(approved.Facts, current.Facts, current.SourceExists))
        {
            InvalidationTrigger trigger = warning.Code switch
            {
                SocialWarningCode.SourceMissing => InvalidationTrigger.SourceMissing,
                SocialWarningCode.EventNameChanged
                    or SocialWarningCode.EventDateChanged
                    or SocialWarningCode.EventHoursChanged
                    or SocialWarningCode.EventLocationChanged => InvalidationTrigger.EventDetailsChanged,
                SocialWarningCode.ProductNameChanged
                    or SocialWarningCode.StorefrontUrlChanged => InvalidationTrigger.ProductDetailsChanged,
                SocialWarningCode.StageChanged => InvalidationTrigger.StageChanged,
                SocialWarningCode.AvailabilityChanged => InvalidationTrigger.AvailabilityChanged,
                _ => throw new InvalidOperationException("Unexpected warning code."),
            };
            if (!expected.Contains(trigger))
            {
                expected.Add(trigger);
            }
        }

        return expected;
    }

    // Changes exactly one field so that it differs visibly (after trimming for text) from the approved value.
    private static (InvalidationFingerprint Current, InvalidationTrigger Expected) Mutate(InvalidationFingerprint approved, int mutation)
    {
        SocialPublicFacts facts = approved.Facts;
        DateTime start = facts.EventStartLocal ?? s_day;
        DateTime end = facts.EventEndLocal ?? s_day;

        return mutation switch
        {
            0 => (approved with { Caption = approved.Caption + "!" }, InvalidationTrigger.CaptionEdited),
            1 => (approved with { Photos = [.. approved.Photos, new FingerprintPhoto("p3", "c3")] }, InvalidationTrigger.PhotosChanged),
            2 => (approved with { Photos = [.. approved.Photos.Select(photo => photo with { Checksum = photo.Checksum + "x" }), new FingerprintPhoto("p3", "c3")] }, InvalidationTrigger.PhotosChanged),
            3 => (approved with { PlannedAtUtc = approved.PlannedAtUtc.AddMinutes(5) }, InvalidationTrigger.PlannedDateChanged),
            4 => (approved with { Platform = approved.Platform == PublishingPlatform.Facebook ? PublishingPlatform.Instagram : PublishingPlatform.Facebook }, InvalidationTrigger.ChannelChanged),
            5 => (approved with { Facts = facts with { EventName = facts.EventName + "x" } }, InvalidationTrigger.EventDetailsChanged),
            6 => (approved with { Facts = facts with { EventStartLocal = start.AddDays(1) } }, InvalidationTrigger.EventDetailsChanged),
            7 => (approved with { Facts = facts with { EventEndLocal = end.AddDays(1) } }, InvalidationTrigger.EventDetailsChanged),
            8 => (approved with { Facts = facts with { EventStartLocal = start.AddHours(1) } }, InvalidationTrigger.EventDetailsChanged),
            9 => (approved with { Facts = facts with { EventEndLocal = end.AddHours(1) } }, InvalidationTrigger.EventDetailsChanged),
            10 => (approved with { Facts = facts with { EventTimezone = facts.EventTimezone + "x" } }, InvalidationTrigger.EventDetailsChanged),
            11 => (approved with { Facts = facts with { EventVenue = facts.EventVenue + "x" } }, InvalidationTrigger.EventDetailsChanged),
            12 => (approved with { Facts = facts with { EventAddress = facts.EventAddress + "x" } }, InvalidationTrigger.EventDetailsChanged),
            13 => (approved with { Facts = facts with { ProductName = facts.ProductName + "x" } }, InvalidationTrigger.ProductDetailsChanged),
            14 => (approved with { Facts = facts with { StorefrontUrl = facts.StorefrontUrl + "x" } }, InvalidationTrigger.ProductDetailsChanged),
            15 => (approved with { Facts = facts with { StageLabel = facts.StageLabel + "x" } }, InvalidationTrigger.StageChanged),
            16 => (approved with { Facts = facts with { Availability = DifferentAvailability(facts.Availability) } }, InvalidationTrigger.AvailabilityChanged),
            17 => (approved with { SourceExists = false }, InvalidationTrigger.SourceMissing),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
        };
    }

    private static AvailabilityState? DifferentAvailability(AvailabilityState? value)
    {
        return value == AvailabilityState.Available ? AvailabilityState.OutOfStock : AvailabilityState.Available;
    }
}
