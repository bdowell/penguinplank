using PenguinPlank.Domain.Marketing;

namespace UnitTests.Marketing;

/// <summary>Unit tests for <see cref="SocialFactsComparer"/>.</summary>
public sealed class SocialFactsComparerTests
{
    private static readonly SocialPublicFacts s_baseline = new(
        EventName: "Holiday Market",
        EventStartLocal: new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Unspecified),
        EventEndLocal: new DateTime(2026, 12, 12, 16, 0, 0, DateTimeKind.Unspecified),
        EventTimezone: "America/Los_Angeles",
        EventVenue: "Pier 39",
        EventAddress: "1 Embarcadero",
        ProductName: "Cherry Board",
        StorefrontUrl: "https://shop.example.com/a",
        StageLabel: "Sanding",
        Availability: AvailabilityState.Available);

    public static TheoryData<SocialWarningCode, SocialPublicFacts> SingleChanges => new()
    {
        { SocialWarningCode.EventNameChanged, s_baseline with { EventName = "Spring Market" } },
        {
            SocialWarningCode.EventDateChanged,
            s_baseline with
            {
                EventStartLocal = new DateTime(2026, 12, 13, 10, 0, 0, DateTimeKind.Unspecified),
                EventEndLocal = new DateTime(2026, 12, 13, 16, 0, 0, DateTimeKind.Unspecified),
            }
        },
        { SocialWarningCode.EventHoursChanged, s_baseline with { EventEndLocal = new DateTime(2026, 12, 12, 17, 0, 0, DateTimeKind.Unspecified) } },
        { SocialWarningCode.EventHoursChanged, s_baseline with { EventTimezone = "America/New_York" } },
        { SocialWarningCode.EventLocationChanged, s_baseline with { EventVenue = "Fort Mason" } },
        { SocialWarningCode.EventLocationChanged, s_baseline with { EventAddress = "2 Main St" } },
        { SocialWarningCode.ProductNameChanged, s_baseline with { ProductName = "Walnut Board" } },
        { SocialWarningCode.StorefrontUrlChanged, s_baseline with { StorefrontUrl = "https://shop.example.com/b" } },
        { SocialWarningCode.StageChanged, s_baseline with { StageLabel = "Finishing" } },
        { SocialWarningCode.AvailabilityChanged, s_baseline with { Availability = AvailabilityState.OutOfStock } },
    };

    [Theory]
    [MemberData(nameof(SingleChanges))]
    public void Compare_SingleChange_ReportsOnlyThatWarning(SocialWarningCode expected, SocialPublicFacts current)
    {
        IReadOnlyList<SocialWarning> warnings = SocialFactsComparer.Compare(s_baseline, current, sourceExists: true);

        SocialWarning warning = Assert.Single(warnings);
        Assert.Equal(expected, warning.Code);
        Assert.False(string.IsNullOrWhiteSpace(warning.Message));
    }

    [Fact]
    public void Compare_EqualFacts_ReturnsNoWarnings()
    {
        Assert.Empty(SocialFactsComparer.Compare(s_baseline, s_baseline with { }, sourceExists: true));
    }

    [Fact]
    public void Compare_BlankAndMissingText_CompareEqual()
    {
        SocialPublicFacts snapshot = s_baseline with { StageLabel = null };
        SocialPublicFacts current = s_baseline with { StageLabel = "  " };

        Assert.Empty(SocialFactsComparer.Compare(snapshot, current, sourceExists: true));
    }

    [Fact]
    public void Compare_SourceMissing_ReturnsOnlySourceMissing()
    {
        IReadOnlyList<SocialWarning> warnings = SocialFactsComparer.Compare(s_baseline, new SocialPublicFacts(), sourceExists: false);

        Assert.Equal(SocialWarningCode.SourceMissing, Assert.Single(warnings).Code);
    }

    [Fact]
    public void Compare_EverythingChanged_ReturnsWarningsInDesignOrder()
    {
        var current = new SocialPublicFacts(
            EventName: "x",
            EventStartLocal: new DateTime(2027, 1, 1, 8, 0, 0, DateTimeKind.Unspecified),
            EventEndLocal: new DateTime(2027, 1, 1, 9, 0, 0, DateTimeKind.Unspecified),
            EventTimezone: "UTC",
            EventVenue: "x",
            EventAddress: "x",
            ProductName: "x",
            StorefrontUrl: "x",
            StageLabel: "x",
            Availability: AvailabilityState.Unknown);

        SocialWarningCode[] codes = SocialFactsComparer.Compare(s_baseline, current, sourceExists: true)
            .Select(warning => warning.Code)
            .ToArray();

        SocialWarningCode[] expected =
        [
            SocialWarningCode.EventNameChanged,
            SocialWarningCode.EventDateChanged,
            SocialWarningCode.EventHoursChanged,
            SocialWarningCode.EventLocationChanged,
            SocialWarningCode.ProductNameChanged,
            SocialWarningCode.StorefrontUrlChanged,
            SocialWarningCode.StageChanged,
            SocialWarningCode.AvailabilityChanged,
        ];
        Assert.Equal(expected, codes);
    }
}
