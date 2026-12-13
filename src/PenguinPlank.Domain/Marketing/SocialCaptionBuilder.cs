using System.Globalization;

namespace PenguinPlank.Domain.Marketing;

/// <summary>
/// Builds the fixed-text captions for each template and channel from <see cref="SocialPublicFacts"/>
/// only. The output is deterministic, and a sentence whose value is missing is left out.
/// </summary>
public static class SocialCaptionBuilder
{
    private const string DateFormat = "ddd, MMM d";
    private const string TimeFormat = "h:mm tt";
    private const string SameDaySeparator = " \u00B7 ";
    private const string RangeSeparator = " \u2013 ";
    private const string LineSeparator = "\n";

    private const string MarketClosing = "Come say hi and see what's new on the table.";
    private const string WorkshopLine = "Made by hand in our workshop.";
    private const string LinkInBioShop = "Link in bio to shop.";
    private const string LinkInBioMore = "Link in bio to see more.";

    private const string MarketHashtags = "#handmade #woodworking #shoplocal #craftmarket";
    private const string ProductHashtags = "#handmade #woodworking #shoplocal";
    private const string BehindTheScenesHashtags = "#behindthescenes #handmade #woodworking";

    /// <summary>Builds the caption for one template and channel.</summary>
    /// <param name="template">The template to fill.</param>
    /// <param name="facts">The public facts. Missing values leave their sentence out.</param>
    /// <param name="channel">The channel the caption is shaped for.</param>
    /// <returns>The caption, with lines separated by a line feed. It can be empty when every value is missing.</returns>
    public static string Build(SocialTemplate template, SocialPublicFacts facts, SocialChannel channel)
    {
        ArgumentNullException.ThrowIfNull(facts);

        List<string> lines = template switch
        {
            SocialTemplate.MarketAnnouncement => BuildMarket(facts, channel),
            SocialTemplate.ProductRestock => BuildRestock(facts, channel),
            SocialTemplate.BehindTheScenes => BuildBehindTheScenes(facts, channel),
            _ => throw new ArgumentOutOfRangeException(nameof(template), template, "Unknown social template."),
        };

        return string.Join(LineSeparator, lines);
    }

    /// <summary>Formats the event date and hours line, or <see langword="null"/> when no start is known.</summary>
    /// <param name="start">The local event start.</param>
    /// <param name="end">The local event end.</param>
    /// <returns>For example "Sat, Dec 12 (middle dot) 10:00 AM (en dash) 4:00 PM" for a one-day event.</returns>
    public static string? FormatEventWhen(DateTime? start, DateTime? end)
    {
        if (start is not DateTime startValue)
        {
            return null;
        }

        CultureInfo culture = CultureInfo.InvariantCulture;
        string startDate = startValue.ToString(DateFormat, culture);
        string startTime = startValue.ToString(TimeFormat, culture);

        if (end is not DateTime endValue)
        {
            return startDate + SameDaySeparator + startTime;
        }

        string endTime = endValue.ToString(TimeFormat, culture);
        if (startValue.Date == endValue.Date)
        {
            return startDate + SameDaySeparator + startTime + RangeSeparator + endTime;
        }

        return startDate + ", " + startTime + RangeSeparator + endValue.ToString(DateFormat, culture) + ", " + endTime;
    }

    /// <summary>Formats the event location as "Venue, Address", or whichever exists.</summary>
    /// <param name="venue">The venue, if known.</param>
    /// <param name="address">The address, if known.</param>
    /// <returns>The location, or <see langword="null"/> when neither is known.</returns>
    public static string? FormatLocation(string? venue, string? address)
    {
        string? cleanVenue = Clean(venue);
        string? cleanAddress = Clean(address);

        if (cleanVenue is not null && cleanAddress is not null)
        {
            return cleanVenue + ", " + cleanAddress;
        }

        return cleanVenue ?? cleanAddress;
    }

    private static List<string> BuildMarket(SocialPublicFacts facts, SocialChannel channel)
    {
        var lines = new List<string>();
        string? name = Clean(facts.EventName);
        if (name is not null)
        {
            lines.Add("We'll be at " + name + "!");
        }

        AddIfPresent(lines, FormatEventWhen(facts.EventStartLocal, facts.EventEndLocal));
        AddIfPresent(lines, FormatLocation(facts.EventVenue, facts.EventAddress));
        lines.Add(MarketClosing);
        AddHashtags(lines, channel, MarketHashtags);
        return lines;
    }

    private static List<string> BuildRestock(SocialPublicFacts facts, SocialChannel channel)
    {
        var lines = new List<string>();
        string? name = Clean(facts.ProductName);
        string? url = Clean(facts.StorefrontUrl);
        bool isAvailable = facts.Availability == AvailabilityState.Available;

        if (name is not null)
        {
            string lead = isAvailable ? "Back in stock: " : "Spotlight: ";
            lines.Add(lead + name + ".");
        }

        lines.Add(WorkshopLine);

        if (url is not null)
        {
            if (channel == SocialChannel.Facebook)
            {
                lines.Add((isAvailable ? "Shop it here: " : "Take a look: ") + url);
            }
            else
            {
                lines.Add(isAvailable ? LinkInBioShop : LinkInBioMore);
            }
        }

        AddHashtags(lines, channel, ProductHashtags);
        return lines;
    }

    private static List<string> BuildBehindTheScenes(SocialPublicFacts facts, SocialChannel channel)
    {
        var lines = new List<string>();
        string? name = Clean(facts.ProductName);
        string? stage = Clean(facts.StageLabel);

        if (name is not null)
        {
            lines.Add(stage is not null
                ? "A peek behind the scenes: " + name + " is in the " + stage + " stage in the workshop."
                : "A peek behind the scenes: we're working on " + name + " in the workshop.");
        }

        AddHashtags(lines, channel, BehindTheScenesHashtags);
        return lines;
    }

    private static void AddHashtags(List<string> lines, SocialChannel channel, string hashtags)
    {
        if (channel == SocialChannel.Instagram)
        {
            lines.Add(hashtags);
        }
    }

    private static void AddIfPresent(List<string> lines, string? line)
    {
        if (line is not null)
        {
            lines.Add(line);
        }
    }

    private static string? Clean(string? value)
    {
        string? trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
