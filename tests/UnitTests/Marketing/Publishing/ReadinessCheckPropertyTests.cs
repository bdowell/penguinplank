using CsCheck;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 19: Readiness check matches the rules exactly**
/// <para>
/// For any draft, photo choice, planned time, current time, post intent, event instants, platform limits, image
/// confirmation and acknowledged warning set, <see cref="ApprovalReadiness"/> returns a violation for each rule that
/// is broken and no violation when none is broken, including a HappeningNow post planned exactly at event start and
/// a Recap planned exactly at the end boundary.
/// </para>
/// Validates: Requirements 9.5, 10.8, 10.11, 12.6, 12.7, 12.8, 27.1, 27.6, 27.11
/// </summary>
public sealed class ReadinessCheckPropertyTests
{
    private const int Iterations = 1000;

    private static readonly DateTimeOffset s_now = new(2027, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly SocialWarningCode[] s_warningCodes = Enum.GetValues<SocialWarningCode>();

    // Boundary offsets (0, +/-1 s, +/-1 tick) are sampled often next to broad offsets of up to three days.
    private static readonly Gen<long> s_genOffsetTicks = Gen.Frequency(
        (3, Gen.OneOfConst(0L, TimeSpan.TicksPerSecond, -TimeSpan.TicksPerSecond, 1L, -1L)),
        (2, Gen.Long[-3 * TimeSpan.TicksPerDay, 3 * TimeSpan.TicksPerDay]));

    private static readonly Gen<long> s_genLeadTicks = Gen.Frequency(
        (1, Gen.Const(0L)),
        (3, Gen.Long[0L, TimeSpan.TicksPerHour]));

    private static readonly Gen<PublishingPlatform> s_genPlatform = Gen.OneOfConst(
        PublishingPlatform.Facebook,
        PublishingPlatform.Instagram);

    private static readonly Gen<SocialWarningCode[]> s_genWarnings =
        Gen.OneOfConst(s_warningCodes).List[0, 5].Select(list => list.ToArray());

    private static readonly Gen<ApprovalReadinessRequest> s_genCase = Gen.Select(
        Gen.Select(
            s_genPlatform,
            Gen.Frequency((4, Gen.Const(1)), (1, Gen.Int[0, 3])),
            Gen.Frequency((4, Gen.Const(true)), (1, Gen.Const(false)))),
        Gen.Select(
            Gen.Frequency((1, Gen.Const(true)), (4, Gen.Const(false))),
            Gen.Int[0, 25],
            Gen.Bool,
            Gen.Int[1, 20],
            Gen.Int[1, 20]),
        Gen.Select(
            Gen.Frequency(
                (3, Gen.Const(SocialSourceType.Event)),
                (1, Gen.OneOfConst(SocialSourceType.Product, SocialSourceType.Variant, SocialSourceType.Batch))),
            Gen.Int[0, 3],
            Gen.Frequency((5, Gen.Const(true)), (1, Gen.Const(false))),
            Gen.Long[-2 * TimeSpan.TicksPerDay, 2 * TimeSpan.TicksPerDay],
            Gen.Long[1L, 2 * TimeSpan.TicksPerDay]),
        Gen.Select(Gen.Int[0, 3], s_genOffsetTicks, s_genLeadTicks),
        Gen.Select(
            s_genWarnings,
            s_genWarnings,
            Gen.Bool,
            Gen.Long[0L, 48 * TimeSpan.TicksPerHour],
            s_genOffsetTicks))
        .Select(parts =>
        {
            (PublishingPlatform platform, int photoCount, bool isImageConfirmed) = parts.Item1;
            (bool isBlank, int runeCount, bool useEmoji, int facebookLimit, int instagramLimit) = parts.Item2;
            (SocialSourceType sourceType, int intentChoice, bool hasInstants, long startOffset, long duration) = parts.Item3;
            (int anchor, long delta, long leadTicks) = parts.Item4;
            (SocialWarningCode[] current, SocialWarningCode[] acknowledged, bool hasCapture, long window, long ageDelta) = parts.Item5;

            string caption = isBlank || runeCount == 0
                ? new string(' ', runeCount)
                : string.Concat(Enumerable.Repeat(useEmoji ? "\U0001F600" : "x", runeCount));
            DateTimeOffset start = s_now + TimeSpan.FromTicks(startOffset);
            DateTimeOffset end = start + TimeSpan.FromTicks(duration);
            TimeSpan lead = TimeSpan.FromTicks(leadTicks);
            DateTimeOffset planned = (anchor switch
            {
                0 => s_now + lead,
                1 => start,
                2 => end,
                _ => s_now,
            }) + TimeSpan.FromTicks(delta);
            TimeSpan stalenessWindow = TimeSpan.FromTicks(window);

            return new ApprovalReadinessRequest
            {
                Platform = platform,
                PhotoCount = photoCount,
                Caption = caption,
                CaptionLimits = new CaptionLimits(facebookLimit, instagramLimit),
                PlannedAtUtc = planned,
                Now = s_now,
                MinimumLead = lead,
                SourceType = sourceType,
                PostIntent = intentChoice == 0 ? null : (PostIntent)(intentChoice - 1),
                EventInstants = hasInstants ? new EventInstants(start, end) : null,
                CurrentWarningCodes = current,
                AcknowledgedWarningCodes = acknowledged,
                IsImageConfirmed = isImageConfirmed,
                AvailabilityCapturedAtUtc = hasCapture ? s_now - (stalenessWindow + TimeSpan.FromTicks(ageDelta)) : null,
                AvailabilityStalenessWindow = stalenessWindow,
            };
        });

    // Valid by construction: an event draft whose planned time sits on a window boundary or inside it.
    private static readonly Gen<ApprovalReadinessRequest> s_genReadyRequest = Gen.Select(
        s_genPlatform,
        Gen.Int[0, 2],
        Gen.Long[0L, 2 * TimeSpan.TicksPerDay],
        Gen.Select(
            Gen.Frequency((1, Gen.Const(0L)), (3, Gen.Long[0L, TimeSpan.TicksPerDay])),
            Gen.Long[1L, TimeSpan.TicksPerDay],
            s_genLeadTicks),
        Gen.Select(s_genWarnings, Gen.Int[1, 20], Gen.Bool))
        .Select(parts =>
        {
            (PublishingPlatform platform, int intentIndex, long plannedAhead) = (parts.Item1, parts.Item2, parts.Item3);
            (long inset, long span, long leadTicks) = parts.Item4;
            (SocialWarningCode[] warnings, int captionLength, bool hasCapture) = parts.Item5;

            TimeSpan lead = TimeSpan.FromTicks(leadTicks);
            DateTimeOffset planned = s_now + lead + TimeSpan.FromTicks(plannedAhead);
            PostIntent intent = (PostIntent)intentIndex;
            EventInstants instants = intent switch
            {
                PostIntent.Announcement => new EventInstants(
                    planned + TimeSpan.FromTicks(span),
                    planned + TimeSpan.FromTicks(span) + TimeSpan.FromTicks(inset + 1)),
                PostIntent.HappeningNow => new EventInstants(
                    planned - TimeSpan.FromTicks(inset),
                    planned + TimeSpan.FromTicks(span)),
                _ => new EventInstants(
                    planned - TimeSpan.FromTicks(inset) - TimeSpan.FromTicks(span),
                    planned - TimeSpan.FromTicks(inset)),
            };

            return new ApprovalReadinessRequest
            {
                Platform = platform,
                PhotoCount = 1,
                Caption = new string('x', captionLength),
                CaptionLimits = new CaptionLimits(20, 20),
                PlannedAtUtc = planned,
                Now = s_now,
                MinimumLead = lead,
                SourceType = SocialSourceType.Event,
                PostIntent = intent,
                EventInstants = instants,
                CurrentWarningCodes = warnings,
                AcknowledgedWarningCodes = [.. warnings, .. s_warningCodes.Take(1)],
                IsImageConfirmed = true,
                AvailabilityCapturedAtUtc = hasCapture ? s_now - TimeSpan.FromHours(1) : null,
                AvailabilityStalenessWindow = TimeSpan.FromHours(1),
            };
        });

    [Fact]
    public void Check_AnyInputs_ReportsExactlyTheBrokenRulesInFixedOrder()
    {
        s_genCase.Sample(
            request =>
            {
                ApprovalViolationCode[] expected = ExpectedCodes(request);

                ApprovalReadinessResult result = ApprovalReadiness.Check(request);

                return result.Violations.Select(violation => violation.Code).SequenceEqual(expected)
                    && result.IsReady == (expected.Length == 0);
            },
            iter: Iterations);
    }

    [Fact]
    public void Check_NoRuleBroken_IsReadyIncludingWindowBoundaries()
    {
        s_genReadyRequest.Sample(
            request => ApprovalReadiness.Check(request).IsReady,
            iter: Iterations);
    }

    // An independent restatement of the approval rules, written against raw comparisons rather than IntentWindow.
    private static ApprovalViolationCode[] ExpectedCodes(ApprovalReadinessRequest request)
    {
        List<ApprovalViolationCode> codes = [];
        if (request.PhotoCount != 1)
        {
            codes.Add(ApprovalViolationCode.PhotoCountNotOne);
        }

        if (request.Caption.All(char.IsWhiteSpace))
        {
            codes.Add(ApprovalViolationCode.CaptionEmpty);
        }
        else if (request.Caption.EnumerateRunes().Count() > (request.Platform == PublishingPlatform.Facebook
            ? request.CaptionLimits.FacebookMaximumLength
            : request.CaptionLimits.InstagramMaximumLength))
        {
            codes.Add(ApprovalViolationCode.CaptionTooLong);
        }

        if (request.PlannedAtUtc < request.Now + request.MinimumLead)
        {
            codes.Add(ApprovalViolationCode.PlannedTimeTooSoon);
        }

        if (request.CurrentWarningCodes.Any(code => !request.AcknowledgedWarningCodes.Contains(code)))
        {
            codes.Add(ApprovalViolationCode.WarningNotAcknowledged);
        }

        if (!request.IsImageConfirmed)
        {
            codes.Add(ApprovalViolationCode.ImageNotConfirmed);
        }

        bool isEvent = request.SourceType == SocialSourceType.Event;
        EventInstants? instants = request.EventInstants;
        PostIntent? intent = request.PostIntent;
        bool hasEventContext = isEvent && intent is not null && instants is not null;
        if (!isEvent)
        {
            if (intent is not null)
            {
                codes.Add(ApprovalViolationCode.IntentNotApplicable);
            }
        }
        else if (intent is null)
        {
            codes.Add(ApprovalViolationCode.IntentMissing);
        }
        else if (instants is null)
        {
            codes.Add(ApprovalViolationCode.EventTimesUnavailable);
        }
        else if (!IsInsideWindow(intent.Value, instants, request.PlannedAtUtc))
        {
            codes.Add(ApprovalViolationCode.PlannedTimeOutsideIntentWindow);
        }

        bool eventExpired = hasEventContext
            && ((intent == PostIntent.Announcement && request.Now >= instants!.StartUtc)
                || (intent == PostIntent.HappeningNow && request.Now >= instants!.EndBoundaryUtc));
        bool availabilityAged = request.AvailabilityCapturedAtUtc is DateTimeOffset capturedAt
            && request.Now - capturedAt > request.AvailabilityStalenessWindow;
        if (eventExpired || availabilityAged)
        {
            codes.Add(ApprovalViolationCode.ContentStale);
        }

        return [.. codes];
    }

    private static bool IsInsideWindow(PostIntent intent, EventInstants instants, DateTimeOffset planned)
    {
        return intent switch
        {
            PostIntent.Announcement => planned < instants.StartUtc,
            PostIntent.HappeningNow => planned >= instants.StartUtc && planned < instants.EndBoundaryUtc,
            _ => planned >= instants.EndBoundaryUtc,
        };
    }
}
