using System.Globalization;

namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The pure pre-approval check. It lists every rule that is broken. Nothing is stored or published.</summary>
public static class ApprovalReadiness
{
    /// <summary>Checks a draft against the approval rules.</summary>
    /// <remarks>
    /// Rules, in report order: exactly one photo; caption non-blank and within the platform limit; planned time at
    /// least <see cref="ApprovalReadinessRequest.MinimumLead"/> ahead (exactly the lead is accepted); every current
    /// warning acknowledged; final image confirmed; for an event source a chosen intent whose window
    /// (<see cref="IntentWindow.Contains"/>) holds the planned time, and content that is not already stale
    /// (<see cref="StaleContentPolicy"/> at the container-creation check point, so only expiry rules apply and a
    /// correctly scheduled post may be approved ahead of time); for any other source no intent.
    /// </remarks>
    /// <param name="request">The explicit inputs.</param>
    /// <returns>The violations; empty when the draft is ready.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The minimum lead or staleness window is negative.</exception>
    public static ApprovalReadinessResult Check(ApprovalReadinessRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.MinimumLead, TimeSpan.Zero);

        List<ApprovalViolation> violations = [];
        CheckPhoto(request, violations);
        CheckCaption(request, violations);
        CheckLead(request, violations);
        CheckWarnings(request, violations);
        if (!request.IsImageConfirmed)
        {
            violations.Add(new ApprovalViolation(
                ApprovalViolationCode.ImageNotConfirmed,
                "The Owner must confirm the final prepared image."));
        }

        CheckIntent(request, violations);
        return new ApprovalReadinessResult(violations);
    }

    private static void CheckPhoto(ApprovalReadinessRequest request, List<ApprovalViolation> violations)
    {
        if (request.PhotoCount != 1)
        {
            violations.Add(new ApprovalViolation(ApprovalViolationCode.PhotoCountNotOne, "Exactly one photo must be chosen."));
        }
    }

    private static void CheckCaption(ApprovalReadinessRequest request, List<ApprovalViolation> violations)
    {
        if (string.IsNullOrWhiteSpace(request.Caption))
        {
            violations.Add(new ApprovalViolation(ApprovalViolationCode.CaptionEmpty, "The caption must not be empty."));
            return;
        }

        int limit = request.CaptionLimits.For(request.Platform);
        if (request.Caption.EnumerateRunes().Count() > limit)
        {
            violations.Add(new ApprovalViolation(
                ApprovalViolationCode.CaptionTooLong,
                string.Create(CultureInfo.InvariantCulture, $"The caption must be at most {limit} characters.")));
        }
    }

    private static void CheckLead(ApprovalReadinessRequest request, List<ApprovalViolation> violations)
    {
        if (request.PlannedAtUtc < request.Now + request.MinimumLead)
        {
            violations.Add(new ApprovalViolation(
                ApprovalViolationCode.PlannedTimeTooSoon,
                "The planned time must be at least the minimum lead time in the future."));
        }
    }

    private static void CheckWarnings(ApprovalReadinessRequest request, List<ApprovalViolation> violations)
    {
        SocialWarningCode[] missing =
        [
            .. request.CurrentWarningCodes
                .Distinct()
                .Where(code => !request.AcknowledgedWarningCodes.Contains(code))
                .Order(),
        ];
        if (missing.Length > 0)
        {
            violations.Add(new ApprovalViolation(
                ApprovalViolationCode.WarningNotAcknowledged,
                $"Every warning must be acknowledged: {string.Join(", ", missing)}."));
        }
    }

    private static void CheckIntent(ApprovalReadinessRequest request, List<ApprovalViolation> violations)
    {
        EventInstants? instants = null;
        PostIntent? staleIntent = null;
        if (!PostIntentMapper.Applies(request.SourceType))
        {
            if (request.PostIntent is not null)
            {
                violations.Add(new ApprovalViolation(
                    ApprovalViolationCode.IntentNotApplicable,
                    "Only an event post has a post intent."));
            }
        }
        else if (request.PostIntent is not PostIntent intent)
        {
            violations.Add(new ApprovalViolation(ApprovalViolationCode.IntentMissing, "An event post needs a chosen post intent."));
        }
        else if (request.EventInstants is null)
        {
            violations.Add(new ApprovalViolation(
                ApprovalViolationCode.EventTimesUnavailable,
                "The event start and end are needed to check the post intent."));
        }
        else
        {
            instants = request.EventInstants;
            staleIntent = intent;
            if (!IntentWindow.Contains(intent, instants, request.PlannedAtUtc))
            {
                violations.Add(new ApprovalViolation(
                    ApprovalViolationCode.PlannedTimeOutsideIntentWindow,
                    DescribeWindowRule(intent)));
            }
        }

        StaleContentResult stale = StaleContentPolicy.Evaluate(
            new StaleContentInput(staleIntent, request.AvailabilityCapturedAtUtc),
            instants,
            request.Now,
            request.AvailabilityStalenessWindow,
            StaleCheckPoint.ContainerCreation);
        if (stale.Rule is StaleRule rule)
        {
            violations.Add(new ApprovalViolation(ApprovalViolationCode.ContentStale, $"The content is already stale: {rule}.", rule));
        }
    }

    private static string DescribeWindowRule(PostIntent intent)
    {
        return intent switch
        {
            PostIntent.Announcement => "An Announcement must be planned strictly before the event start.",
            PostIntent.HappeningNow => "A HappeningNow post must be planned at or after the event start and before the event end.",
            PostIntent.Recap => "A Recap must be planned at or after the event end.",
            _ => throw new ArgumentOutOfRangeException(nameof(intent)),
        };
    }
}
