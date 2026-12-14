using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="ApprovalReadiness"/> and <see cref="CaptionLimits"/>.</summary>
public sealed class ApprovalReadinessTests
{
    private static readonly TimeSpan s_second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_lead = TimeSpan.FromMinutes(15);
    private static readonly DateTimeOffset s_now = new(2027, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_start = new(2027, 6, 5, 16, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_end = new(2027, 6, 5, 23, 0, 0, TimeSpan.Zero);
    private static readonly EventInstants s_instants = new(s_start, s_end);

    [Fact]
    public void Check_AllRulesSatisfied_IsReady()
    {
        ApprovalReadinessResult result = ApprovalReadiness.Check(EventRequest(PostIntent.Announcement, s_start - s_second));

        Assert.True(result.IsReady);
        Assert.Empty(result.Violations);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Check_PhotoCountNotOne_ReportsPhotoViolation(int photoCount)
    {
        AssertSingle(ApprovalViolationCode.PhotoCountNotOne, Check(photoCount: photoCount));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n\t")]
    public void Check_CaptionBlank_ReportsCaptionEmpty(string caption)
    {
        AssertSingle(ApprovalViolationCode.CaptionEmpty, Check(caption: caption));
    }

    [Theory]
    [InlineData(PublishingPlatform.Instagram, 2200, true)]
    [InlineData(PublishingPlatform.Instagram, 2201, false)]
    [InlineData(PublishingPlatform.Facebook, 2201, true)]
    [InlineData(PublishingPlatform.Facebook, 63206, true)]
    [InlineData(PublishingPlatform.Facebook, 63207, false)]
    public void Check_CaptionLengthAroundPlatformLimit_AcceptsUpToLimit(PublishingPlatform platform, int length, bool expectedReady)
    {
        ApprovalReadinessResult result = Check(platform: platform, caption: new string('x', length));

        if (expectedReady)
        {
            Assert.True(result.IsReady);
        }
        else
        {
            AssertSingle(ApprovalViolationCode.CaptionTooLong, result);
        }
    }

    [Fact]
    public void Check_CaptionOfSurrogatePairs_CountsCharactersNotUtf16Units()
    {
        string emoji = string.Concat(Enumerable.Repeat("\U0001F600", 2200));

        Assert.True(Check(caption: emoji).IsReady);
        AssertSingle(ApprovalViolationCode.CaptionTooLong, Check(caption: emoji + "\U0001F600"));
    }

    [Fact]
    public void Check_CustomCaptionLimits_AreUsed()
    {
        ApprovalReadinessResult result = Check(captionLimits: new CaptionLimits(FacebookMaximumLength: 5, InstagramMaximumLength: 3), caption: "abcd");

        AssertSingle(ApprovalViolationCode.CaptionTooLong, result);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    public void Check_PlannedTimeAroundLead_AcceptsExactlyTheLead(int offsetSeconds, bool expectedReady)
    {
        DateTimeOffset planned = s_now + s_lead + (s_second * offsetSeconds);

        ApprovalReadinessResult result = Check(planned: planned);

        if (expectedReady)
        {
            Assert.True(result.IsReady);
        }
        else
        {
            AssertSingle(ApprovalViolationCode.PlannedTimeTooSoon, result);
        }
    }

    [Fact]
    public void Check_WarningNotAcknowledged_ListsUnacknowledgedCodes()
    {
        ApprovalReadinessResult result = Check(
            current: [SocialWarningCode.StageChanged, SocialWarningCode.AvailabilityChanged, SocialWarningCode.StageChanged],
            acknowledged: [SocialWarningCode.StageChanged]);

        ApprovalViolation violation = AssertSingle(ApprovalViolationCode.WarningNotAcknowledged, result);
        Assert.Contains(nameof(SocialWarningCode.AvailabilityChanged), violation.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(SocialWarningCode.StageChanged), violation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_EveryWarningAcknowledgedInAnyOrder_IsReady()
    {
        ApprovalReadinessResult result = Check(
            current: [SocialWarningCode.StageChanged, SocialWarningCode.AvailabilityChanged],
            acknowledged: [SocialWarningCode.AvailabilityChanged, SocialWarningCode.StageChanged, SocialWarningCode.EventNameChanged]);

        Assert.True(result.IsReady);
    }

    [Fact]
    public void Check_ImageNotConfirmed_ReportsImageViolation()
    {
        AssertSingle(ApprovalViolationCode.ImageNotConfirmed, Check(imageConfirmed: false));
    }

    [Fact]
    public void Check_EventWithoutIntent_ReportsIntentMissing()
    {
        ApprovalReadinessResult result = ApprovalReadiness.Check(EventRequest(null, s_start - s_second));

        AssertSingle(ApprovalViolationCode.IntentMissing, result);
    }

    [Fact]
    public void Check_EventWithoutInstants_ReportsEventTimesUnavailable()
    {
        ApprovalReadinessRequest request = EventRequest(PostIntent.Announcement, s_start - s_second) with { EventInstants = null };

        AssertSingle(ApprovalViolationCode.EventTimesUnavailable, ApprovalReadiness.Check(request));
    }

    [Fact]
    public void Check_NonEventWithIntent_ReportsIntentNotApplicable()
    {
        AssertSingle(ApprovalViolationCode.IntentNotApplicable, Check(intent: PostIntent.Recap));
    }

    [Fact]
    public void Check_NonEventWithoutIntent_NeedsNoEventTimes()
    {
        Assert.True(Check(sourceType: SocialSourceType.Variant).IsReady);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void Check_AnnouncementAroundEventStart_ReadyOnlyStrictlyBeforeStart(int offsetSeconds, bool expectedReady)
    {
        AssertWindow(PostIntent.Announcement, s_start + (s_second * offsetSeconds), expectedReady);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void Check_HappeningNowAroundEventStart_ReadyFromStartInclusive(int offsetSeconds, bool expectedReady)
    {
        AssertWindow(PostIntent.HappeningNow, s_start + (s_second * offsetSeconds), expectedReady);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void Check_HappeningNowAroundEndBoundary_ReadyOnlyStrictlyBeforeEnd(int offsetSeconds, bool expectedReady)
    {
        AssertWindow(PostIntent.HappeningNow, s_end + (s_second * offsetSeconds), expectedReady);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void Check_RecapAroundEndBoundary_ReadyFromEndInclusive(int offsetSeconds, bool expectedReady)
    {
        AssertWindow(PostIntent.Recap, s_end + (s_second * offsetSeconds), expectedReady);
    }

    [Fact]
    public void Check_RecapDaysAfterEnd_IsReady()
    {
        Assert.True(ApprovalReadiness.Check(EventRequest(PostIntent.Recap, s_end.AddDays(30))).IsReady);
    }

    [Fact]
    public void Check_HappeningNowApprovedDaysAhead_IsReadyWhenPlannedInsideWindow()
    {
        ApprovalReadinessRequest request = EventRequest(PostIntent.HappeningNow, s_start.AddHours(1)) with { Now = s_start.AddDays(-4) };

        Assert.True(ApprovalReadiness.Check(request).IsReady);
    }

    [Fact]
    public void Check_EventWithoutEnd_UsesNextLocalMidnightAsExclusiveEnd()
    {
        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        EventInstants instants = EventInstants.FromLocal(new DateTime(2027, 6, 5, 9, 0, 0), null, zone);
        ApprovalReadinessRequest request = EventRequest(PostIntent.HappeningNow, instants.EndBoundaryUtc - s_second) with { EventInstants = instants };

        Assert.True(ApprovalReadiness.Check(request).IsReady);
        AssertSingle(
            ApprovalViolationCode.PlannedTimeOutsideIntentWindow,
            ApprovalReadiness.Check(request with { PlannedAtUtc = instants.EndBoundaryUtc }));
        Assert.True(ApprovalReadiness.Check(request with { PostIntent = PostIntent.Recap, PlannedAtUtc = instants.EndBoundaryUtc }).IsReady);
    }

    [Fact]
    public void Check_WindowViolation_MessageNamesTheRule()
    {
        ApprovalReadinessResult result = ApprovalReadiness.Check(EventRequest(PostIntent.Recap, s_end - s_second));

        ApprovalViolation violation = AssertSingle(ApprovalViolationCode.PlannedTimeOutsideIntentWindow, result);
        Assert.Contains("Recap", violation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_AnnouncementApprovedAfterEventStart_ReportsContentStale()
    {
        ApprovalReadinessRequest request = EventRequest(PostIntent.Announcement, s_start - s_second) with { Now = s_start, MinimumLead = TimeSpan.Zero };

        ApprovalReadinessResult result = ApprovalReadiness.Check(request);

        Assert.Contains(result.Violations, violation => violation.Code == ApprovalViolationCode.ContentStale && violation.StaleRule == StaleRule.AnnouncementEventStarted);
    }

    [Fact]
    public void Check_HappeningNowApprovedAfterEventEnd_ReportsContentStale()
    {
        ApprovalReadinessRequest request = EventRequest(PostIntent.HappeningNow, s_end.AddDays(1)) with { Now = s_end };

        ApprovalReadinessResult result = ApprovalReadiness.Check(request);

        Assert.Contains(result.Violations, violation => violation.StaleRule == StaleRule.HappeningNowEventEnded);
    }

    [Fact]
    public void Check_RecapApprovedBeforeEnd_IsNotStaleAtApproval()
    {
        ApprovalReadinessRequest request = EventRequest(PostIntent.Recap, s_end.AddHours(1)) with { Now = s_start.AddDays(-2) };

        Assert.True(ApprovalReadiness.Check(request).IsReady);
    }

    [Theory]
    [InlineData(24, true)]
    [InlineData(25, false)]
    public void Check_AvailabilityAgeAroundWindow_StaleOnlyWhenOlderThanWindow(int ageHours, bool expectedReady)
    {
        ApprovalReadinessResult result = Check(
            sourceType: SocialSourceType.Variant,
            capturedAt: s_now - TimeSpan.FromHours(ageHours));

        if (expectedReady)
        {
            Assert.True(result.IsReady);
        }
        else
        {
            ApprovalViolation violation = AssertSingle(ApprovalViolationCode.ContentStale, result);
            Assert.Equal(StaleRule.AvailabilityAged, violation.StaleRule);
        }
    }

    [Fact]
    public void Check_SeveralRulesBroken_ReportsEachInFixedOrder()
    {
        ApprovalReadinessResult result = Check(
            sourceType: SocialSourceType.Event,
            photoCount: 0,
            caption: " ",
            planned: s_now,
            current: [SocialWarningCode.StageChanged],
            acknowledged: [],
            imageConfirmed: false);

        Assert.Equal(
            [
                ApprovalViolationCode.PhotoCountNotOne,
                ApprovalViolationCode.CaptionEmpty,
                ApprovalViolationCode.PlannedTimeTooSoon,
                ApprovalViolationCode.WarningNotAcknowledged,
                ApprovalViolationCode.ImageNotConfirmed,
                ApprovalViolationCode.IntentMissing,
            ],
            result.Violations.Select(violation => violation.Code));
    }

    [Fact]
    public void Check_NegativeLead_Throws()
    {
        ApprovalReadinessRequest request = EventRequest(PostIntent.Announcement, s_start - s_second) with { MinimumLead = -s_second };

        Assert.Throws<ArgumentOutOfRangeException>(() => ApprovalReadiness.Check(request));
    }

    [Fact]
    public void Check_NullRequest_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => ApprovalReadiness.Check(null!));
    }

    [Fact]
    public void For_UnknownPlatform_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CaptionLimits().For((PublishingPlatform)99));
    }

    private static ApprovalViolation AssertSingle(ApprovalViolationCode expected, ApprovalReadinessResult result)
    {
        ApprovalViolation violation = Assert.Single(result.Violations);
        Assert.Equal(expected, violation.Code);
        Assert.False(result.IsReady);
        Assert.False(string.IsNullOrWhiteSpace(violation.Message));
        return violation;
    }

    private static void AssertWindow(PostIntent intent, DateTimeOffset planned, bool expectedReady)
    {
        ApprovalReadinessResult result = ApprovalReadiness.Check(EventRequest(intent, planned));

        if (expectedReady)
        {
            Assert.True(result.IsReady);
        }
        else
        {
            AssertSingle(ApprovalViolationCode.PlannedTimeOutsideIntentWindow, result);
        }
    }

    private static ApprovalReadinessRequest EventRequest(PostIntent? intent, DateTimeOffset planned)
    {
        return Request(SocialSourceType.Event, planned) with { PostIntent = intent, EventInstants = s_instants };
    }

    private static ApprovalReadinessResult Check(
        SocialSourceType sourceType = SocialSourceType.Product,
        PublishingPlatform platform = PublishingPlatform.Instagram,
        int photoCount = 1,
        string caption = "Come see us!",
        CaptionLimits? captionLimits = null,
        DateTimeOffset? planned = null,
        IReadOnlyCollection<SocialWarningCode>? current = null,
        IReadOnlyCollection<SocialWarningCode>? acknowledged = null,
        bool imageConfirmed = true,
        PostIntent? intent = null,
        DateTimeOffset? capturedAt = null)
    {
        ApprovalReadinessRequest request = Request(sourceType, planned ?? s_now.AddDays(1)) with
        {
            Platform = platform,
            PhotoCount = photoCount,
            Caption = caption,
            CaptionLimits = captionLimits ?? new CaptionLimits(),
            CurrentWarningCodes = current ?? [],
            AcknowledgedWarningCodes = acknowledged ?? [],
            IsImageConfirmed = imageConfirmed,
            PostIntent = intent,
            AvailabilityCapturedAtUtc = capturedAt,
        };
        return ApprovalReadiness.Check(request);
    }

    private static ApprovalReadinessRequest Request(SocialSourceType sourceType, DateTimeOffset planned)
    {
        return new ApprovalReadinessRequest
        {
            Platform = PublishingPlatform.Instagram,
            PhotoCount = 1,
            Caption = "Come see us!",
            CaptionLimits = new CaptionLimits(),
            PlannedAtUtc = planned,
            Now = s_now,
            MinimumLead = s_lead,
            SourceType = sourceType,
            CurrentWarningCodes = [],
            AcknowledgedWarningCodes = [],
            IsImageConfirmed = true,
            AvailabilityStalenessWindow = TimeSpan.FromHours(24),
        };
    }
}
