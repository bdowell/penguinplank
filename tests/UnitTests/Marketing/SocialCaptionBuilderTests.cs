using PenguinPlank.Domain.Marketing;

namespace UnitTests.Marketing;

/// <summary>Unit tests for <see cref="SocialCaptionBuilder"/> and the pin on <see cref="SocialPublicFacts"/>.</summary>
public sealed class SocialCaptionBuilderTests
{
    private const string SameDayWhen = "Sat, Dec 12 \u00B7 10:00 AM \u2013 4:00 PM";

    private static readonly DateTime s_start = new(2026, 12, 12, 10, 0, 0, DateTimeKind.Unspecified);
    private static readonly DateTime s_end = new(2026, 12, 12, 16, 0, 0, DateTimeKind.Unspecified);

    private static SocialPublicFacts EventFacts() => new(
        EventName: "Holiday Market",
        EventStartLocal: s_start,
        EventEndLocal: s_end,
        EventTimezone: "America/Los_Angeles",
        EventVenue: "Pier 39",
        EventAddress: "1 Embarcadero");

    private static SocialPublicFacts ProductFacts(AvailabilityState? availability) => new(
        ProductName: "Cherry Cutting Board",
        StorefrontUrl: "https://shop.example.com/boards/cherry",
        StageLabel: "Sanding",
        Availability: availability);

    [Fact]
    public void Build_MarketFacebook_UsesFixedText()
    {
        string caption = SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, EventFacts(), SocialChannel.Facebook);

        Assert.Equal(
            "We'll be at Holiday Market!\n" + SameDayWhen + "\nPier 39, 1 Embarcadero\nCome say hi and see what's new on the table.",
            caption);
    }

    [Fact]
    public void Build_MarketInstagram_AddsHashtagLine()
    {
        string caption = SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, EventFacts(), SocialChannel.Instagram);

        Assert.Equal(
            "We'll be at Holiday Market!\n" + SameDayWhen + "\nPier 39, 1 Embarcadero\nCome say hi and see what's new on the table.\n"
            + "#handmade #woodworking #shoplocal #craftmarket",
            caption);
    }

    [Fact]
    public void Build_MarketMultiDay_UsesTwoDateForm()
    {
        SocialPublicFacts facts = EventFacts() with { EventEndLocal = new DateTime(2026, 12, 13, 16, 0, 0, DateTimeKind.Unspecified) };

        string caption = SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, facts, SocialChannel.Facebook);

        Assert.Contains("Sat, Dec 12, 10:00 AM \u2013 Sun, Dec 13, 4:00 PM", caption, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Pier 39", null, "Pier 39")]
    [InlineData(null, "1 Embarcadero", "1 Embarcadero")]
    [InlineData("  ", "", null)]
    public void Build_MarketLocationVariants_PrintsWhicheverExists(string? venue, string? address, string? expectedLocation)
    {
        SocialPublicFacts facts = EventFacts() with { EventVenue = venue, EventAddress = address };

        string caption = SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, facts, SocialChannel.Facebook);

        string expected = "We'll be at Holiday Market!\n" + SameDayWhen + "\n"
            + (expectedLocation is null ? string.Empty : expectedLocation + "\n")
            + "Come say hi and see what's new on the table.";
        Assert.Equal(expected, caption);
    }

    [Fact]
    public void Build_MarketWithoutName_SkipsNameSentence()
    {
        SocialPublicFacts facts = EventFacts() with { EventName = null };

        string caption = SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, facts, SocialChannel.Facebook);

        Assert.DoesNotContain("We'll be at", caption, StringComparison.Ordinal);
        Assert.StartsWith(SameDayWhen, caption, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_MarketWithoutDates_SkipsDateLine()
    {
        SocialPublicFacts facts = EventFacts() with { EventStartLocal = null, EventEndLocal = null };

        string caption = SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, facts, SocialChannel.Facebook);

        Assert.Equal(
            "We'll be at Holiday Market!\nPier 39, 1 Embarcadero\nCome say hi and see what's new on the table.",
            caption);
    }

    [Fact]
    public void Build_MarketStartOnly_PrintsStartWithoutRange()
    {
        SocialPublicFacts facts = EventFacts() with { EventEndLocal = null };

        string caption = SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, facts, SocialChannel.Facebook);

        Assert.Contains("\nSat, Dec 12 \u00B7 10:00 AM\n", caption, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_MarketNoFacts_ReturnsClosingLineOnly()
    {
        string caption = SocialCaptionBuilder.Build(SocialTemplate.MarketAnnouncement, new SocialPublicFacts(), SocialChannel.Facebook);

        Assert.Equal("Come say hi and see what's new on the table.", caption);
    }

    [Fact]
    public void Build_RestockAvailableFacebook_UsesBackInStockWithInlineUrl()
    {
        string caption = SocialCaptionBuilder.Build(SocialTemplate.ProductRestock, ProductFacts(AvailabilityState.Available), SocialChannel.Facebook);

        Assert.Equal(
            "Back in stock: Cherry Cutting Board.\nMade by hand in our workshop.\nShop it here: https://shop.example.com/boards/cherry",
            caption);
    }

    [Fact]
    public void Build_RestockAvailableInstagram_UsesLinkInBio()
    {
        string caption = SocialCaptionBuilder.Build(SocialTemplate.ProductRestock, ProductFacts(AvailabilityState.Available), SocialChannel.Instagram);

        Assert.Equal(
            "Back in stock: Cherry Cutting Board.\nMade by hand in our workshop.\nLink in bio to shop.\n#handmade #woodworking #shoplocal",
            caption);
    }

    [Fact]
    public void Build_RestockAvailableInstagramWithoutUrl_OmitsLinkLine()
    {
        SocialPublicFacts facts = ProductFacts(AvailabilityState.Available) with { StorefrontUrl = null };

        string caption = SocialCaptionBuilder.Build(SocialTemplate.ProductRestock, facts, SocialChannel.Instagram);

        Assert.Equal(
            "Back in stock: Cherry Cutting Board.\nMade by hand in our workshop.\n#handmade #woodworking #shoplocal",
            caption);
    }

    [Fact]
    public void Build_RestockAvailableFacebookWithoutUrl_OmitsLinkLine()
    {
        SocialPublicFacts facts = ProductFacts(AvailabilityState.Available) with { StorefrontUrl = " " };

        string caption = SocialCaptionBuilder.Build(SocialTemplate.ProductRestock, facts, SocialChannel.Facebook);

        Assert.Equal("Back in stock: Cherry Cutting Board.\nMade by hand in our workshop.", caption);
    }

    [Fact]
    public void Build_RestockSpotlightFacebook_UsesSpotlightWording()
    {
        string caption = SocialCaptionBuilder.Build(SocialTemplate.ProductRestock, ProductFacts(AvailabilityState.OutOfStock), SocialChannel.Facebook);

        Assert.Equal(
            "Spotlight: Cherry Cutting Board.\nMade by hand in our workshop.\nTake a look: https://shop.example.com/boards/cherry",
            caption);
    }

    [Fact]
    public void Build_RestockSpotlightInstagram_UsesSeeMoreLinkInBio()
    {
        string caption = SocialCaptionBuilder.Build(SocialTemplate.ProductRestock, ProductFacts(AvailabilityState.Stale), SocialChannel.Instagram);

        Assert.Equal(
            "Spotlight: Cherry Cutting Board.\nMade by hand in our workshop.\nLink in bio to see more.\n#handmade #woodworking #shoplocal",
            caption);
    }

    [Fact]
    public void Build_RestockWithoutProductName_SkipsLeadSentence()
    {
        SocialPublicFacts facts = ProductFacts(AvailabilityState.Available) with { ProductName = null };

        string caption = SocialCaptionBuilder.Build(SocialTemplate.ProductRestock, facts, SocialChannel.Facebook);

        Assert.Equal("Made by hand in our workshop.\nShop it here: https://shop.example.com/boards/cherry", caption);
    }

    [Theory]
    [InlineData(SocialChannel.Facebook)]
    [InlineData(SocialChannel.Instagram)]
    public void Build_RestockNotAvailable_NeverUsesStockWording(SocialChannel channel)
    {
        AvailabilityState?[] states = [AvailabilityState.OutOfStock, AvailabilityState.Stale, AvailabilityState.Unknown, null];
        string[] forbidden = ["back in stock", "restocked", "available now"];

        foreach (AvailabilityState? state in states)
        {
            string caption = SocialCaptionBuilder.Build(SocialTemplate.ProductRestock, ProductFacts(state), channel);

            foreach (string word in forbidden)
            {
                Assert.DoesNotContain(word, caption, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void Build_RestockAvailable_ContainsBackInStock()
    {
        string caption = SocialCaptionBuilder.Build(SocialTemplate.ProductRestock, ProductFacts(AvailabilityState.Available), SocialChannel.Facebook);

        Assert.Contains("back in stock", caption, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_BehindTheScenesFacebook_NamesStage()
    {
        string caption = SocialCaptionBuilder.Build(SocialTemplate.BehindTheScenes, ProductFacts(null), SocialChannel.Facebook);

        Assert.Equal("A peek behind the scenes: Cherry Cutting Board is in the Sanding stage in the workshop.", caption);
    }

    [Fact]
    public void Build_BehindTheScenesInstagramWithoutStage_UsesWorkingOnWording()
    {
        SocialPublicFacts facts = ProductFacts(null) with { StageLabel = null };

        string caption = SocialCaptionBuilder.Build(SocialTemplate.BehindTheScenes, facts, SocialChannel.Instagram);

        Assert.Equal(
            "A peek behind the scenes: we're working on Cherry Cutting Board in the workshop.\n#behindthescenes #handmade #woodworking",
            caption);
    }

    [Fact]
    public void Build_BehindTheScenesWithoutProductName_LeavesSentenceOut()
    {
        SocialPublicFacts facts = ProductFacts(null) with { ProductName = null };

        Assert.Equal(string.Empty, SocialCaptionBuilder.Build(SocialTemplate.BehindTheScenes, facts, SocialChannel.Facebook));
        Assert.Equal(
            "#behindthescenes #handmade #woodworking",
            SocialCaptionBuilder.Build(SocialTemplate.BehindTheScenes, facts, SocialChannel.Instagram));
    }

    [Fact]
    public void Build_AnyTemplateAndChannel_IsDeterministic()
    {
        foreach (SocialTemplate template in Enum.GetValues<SocialTemplate>())
        {
            foreach (SocialChannel channel in Enum.GetValues<SocialChannel>())
            {
                SocialPublicFacts facts = EventFacts() with { ProductName = "Board", StageLabel = "Cut" };

                Assert.Equal(
                    SocialCaptionBuilder.Build(template, facts, channel),
                    SocialCaptionBuilder.Build(template, facts, channel));
            }
        }
    }

    [Fact]
    public void SocialPublicFacts_PublicProperties_AreExactlyTheTenAllowedNames()
    {
        string[] allowed =
        [
            "Availability",
            "EventAddress",
            "EventEndLocal",
            "EventName",
            "EventStartLocal",
            "EventTimezone",
            "EventVenue",
            "ProductName",
            "StageLabel",
            "StorefrontUrl",
        ];

        string[] actual = typeof(SocialPublicFacts)
            .GetProperties()
            .Select(property => property.Name)
            .Where(name => name != "EqualityContract")
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(allowed, actual);
    }
}
