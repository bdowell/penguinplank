using System.Reflection;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="ApprovalInvalidationPolicy"/> and <see cref="InvalidationFingerprint"/>.</summary>
public sealed class ApprovalInvalidationPolicyTests
{
    private static readonly DateTime s_start = new(2027, 6, 5, 9, 0, 0);
    private static readonly DateTime s_end = new(2027, 6, 5, 16, 0, 0);
    private static readonly DateTimeOffset s_planned = new(2027, 6, 1, 17, 0, 0, TimeSpan.Zero);

    public static TheoryData<string, InvalidationFingerprint, InvalidationTrigger> Changes => new()
    {
        { "caption", Fingerprint(caption: "Edited"), InvalidationTrigger.CaptionEdited },
        { "photoChecksum", Fingerprint(photos: [new FingerprintPhoto("p1", "other")]), InvalidationTrigger.PhotosChanged },
        { "photoAdded", Fingerprint(photos: [new FingerprintPhoto("p1", "c1"), new FingerprintPhoto("p2", "c2")]), InvalidationTrigger.PhotosChanged },
        { "photoRemoved", Fingerprint(photos: []), InvalidationTrigger.PhotosChanged },
        { "planned", Fingerprint(planned: s_planned.AddMinutes(1)), InvalidationTrigger.PlannedDateChanged },
        { "channel", Fingerprint(platform: PublishingPlatform.Facebook), InvalidationTrigger.ChannelChanged },
        { "eventName", Fingerprint(Facts() with { EventName = "Other market" }), InvalidationTrigger.EventDetailsChanged },
        { "eventStartDate", Fingerprint(Facts() with { EventStartLocal = s_start.AddDays(1) }), InvalidationTrigger.EventDetailsChanged },
        { "eventEndDate", Fingerprint(Facts() with { EventEndLocal = s_end.AddDays(1) }), InvalidationTrigger.EventDetailsChanged },
        { "eventStartHours", Fingerprint(Facts() with { EventStartLocal = s_start.AddHours(1) }), InvalidationTrigger.EventDetailsChanged },
        { "eventEndHours", Fingerprint(Facts() with { EventEndLocal = s_end.AddHours(1) }), InvalidationTrigger.EventDetailsChanged },
        { "timezone", Fingerprint(Facts() with { EventTimezone = "America/New_York" }), InvalidationTrigger.EventDetailsChanged },
        { "venue", Fingerprint(Facts() with { EventVenue = "Other hall" }), InvalidationTrigger.EventDetailsChanged },
        { "address", Fingerprint(Facts() with { EventAddress = "2 Other St" }), InvalidationTrigger.EventDetailsChanged },
        { "productName", Fingerprint(Facts() with { ProductName = "Other plank" }), InvalidationTrigger.ProductDetailsChanged },
        { "storefront", Fingerprint(Facts() with { StorefrontUrl = "https://shop.example/other" }), InvalidationTrigger.ProductDetailsChanged },
        { "stage", Fingerprint(Facts() with { StageLabel = "Finishing" }), InvalidationTrigger.StageChanged },
        { "availability", Fingerprint(Facts() with { Availability = AvailabilityState.OutOfStock }), InvalidationTrigger.AvailabilityChanged },
        { "sourceMissing", Fingerprint(sourceExists: false), InvalidationTrigger.SourceMissing },
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public void Evaluate_ApprovedAndRelevantChange_InvalidatesWithTrigger(
        string change,
        InvalidationFingerprint current,
        InvalidationTrigger expected)
    {
        ApprovalInvalidationResult result = ApprovalInvalidationPolicy.Evaluate(ApprovalState.Approved, Fingerprint(), current);

        Assert.NotEmpty(change);
        Assert.Equal(ApprovalState.Invalidated, result.State);
        Assert.True(result.IsNewlyInvalidated);
        Assert.Equal(expected, result.Trigger);
    }

    [Fact]
    public void Evaluate_NothingChanged_StaysApproved()
    {
        ApprovalInvalidationResult result = ApprovalInvalidationPolicy.Evaluate(ApprovalState.Approved, Fingerprint(), Fingerprint());

        Assert.Equal(ApprovalState.Approved, result.State);
        Assert.Empty(result.Triggers);
        Assert.Null(result.Trigger);
        Assert.False(result.IsNewlyInvalidated);
    }

    [Fact]
    public void Evaluate_OnlySurroundingWhitespaceDiffers_StaysApproved()
    {
        InvalidationFingerprint current = Fingerprint(Facts() with { EventName = "  Saturday market  ", EventVenue = "Main hall " });

        ApprovalInvalidationResult result = ApprovalInvalidationPolicy.Evaluate(ApprovalState.Approved, Fingerprint(), current);

        Assert.Equal(ApprovalState.Approved, result.State);
        Assert.Empty(result.Triggers);
    }

    [Fact]
    public void Evaluate_SourceMissing_ReportsOnlySourceMissingFromFacts()
    {
        InvalidationFingerprint current = Fingerprint(Facts() with { EventName = "Gone" }, sourceExists: false);

        ApprovalInvalidationResult result = ApprovalInvalidationPolicy.Evaluate(ApprovalState.Approved, Fingerprint(), current);

        Assert.Equal([InvalidationTrigger.SourceMissing], result.Triggers);
    }

    [Fact]
    public void Evaluate_SeveralChanges_ListsAllInPrecedenceOrderWithoutDuplicates()
    {
        InvalidationFingerprint current = Fingerprint(
            Facts() with { EventName = "Other", EventVenue = "Other hall", ProductName = "Other plank", StageLabel = "Finishing", Availability = null },
            caption: "Edited",
            platform: PublishingPlatform.Facebook);

        ApprovalInvalidationResult result = ApprovalInvalidationPolicy.Evaluate(ApprovalState.Approved, Fingerprint(), current);

        Assert.Equal(
            [
                InvalidationTrigger.CaptionEdited,
                InvalidationTrigger.ChannelChanged,
                InvalidationTrigger.EventDetailsChanged,
                InvalidationTrigger.ProductDetailsChanged,
                InvalidationTrigger.StageChanged,
                InvalidationTrigger.AvailabilityChanged,
            ],
            result.Triggers);
        Assert.Equal(InvalidationTrigger.CaptionEdited, result.Trigger);
    }

    [Theory]
    [InlineData(ApprovalState.Pending)]
    [InlineData(ApprovalState.Invalidated)]
    [InlineData(ApprovalState.Withdrawn)]
    public void Evaluate_StateNotApproved_ReturnsStateUnchanged(ApprovalState state)
    {
        InvalidationFingerprint current = Fingerprint(caption: "Edited", sourceExists: false);

        ApprovalInvalidationResult result = ApprovalInvalidationPolicy.Evaluate(state, Fingerprint(), current);

        Assert.Equal(state, result.State);
        Assert.Empty(result.Triggers);
    }

    [Fact]
    public void Fingerprint_Properties_ArePinned()
    {
        Assert.Equal(
            ["Caption", "Facts", "Photos", "PlannedAtUtc", "Platform", "SourceExists"],
            PropertyNames(typeof(InvalidationFingerprint)));
        Assert.Equal(["Checksum", "PhotoId"], PropertyNames(typeof(FingerprintPhoto)));
    }

    [Fact]
    public void Fingerprint_FactsProperty_IsThePlannersSocialPublicFacts()
    {
        PropertyInfo facts = typeof(InvalidationFingerprint).GetProperty(nameof(InvalidationFingerprint.Facts))!;

        Assert.Equal(typeof(SocialPublicFacts), facts.PropertyType);
    }

    internal static InvalidationFingerprint Fingerprint(
        SocialPublicFacts? facts = null,
        string caption = "Come see us!",
        IReadOnlyList<FingerprintPhoto>? photos = null,
        DateTimeOffset? planned = null,
        PublishingPlatform platform = PublishingPlatform.Instagram,
        bool sourceExists = true)
    {
        return new InvalidationFingerprint(
            caption,
            photos ?? [new FingerprintPhoto("p1", "c1")],
            planned ?? s_planned,
            platform,
            facts ?? Facts(),
            sourceExists);
    }

    private static string[] PropertyNames(Type type)
    {
        return
        [
            .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.Name != "EqualityContract")
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal),
        ];
    }

    private static SocialPublicFacts Facts()
    {
        return new SocialPublicFacts(
            EventName: "Saturday market",
            EventStartLocal: s_start,
            EventEndLocal: s_end,
            EventTimezone: "America/Los_Angeles",
            EventVenue: "Main hall",
            EventAddress: "1 Main St",
            ProductName: "Plank",
            StorefrontUrl: "https://shop.example/plank",
            StageLabel: "Carving",
            Availability: AvailabilityState.Available);
    }
}
