using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.Web.Marketing;

/// <summary>
/// Display text, status tones and the small pure rules the social content planner pages share.
/// </summary>
/// <remarks>
/// Every value here is a plain function of its inputs, so the pages stay thin and the rules are tested without rendering.
/// The wire values (<c>Draft</c>, <c>Scheduled</c>, <c>ProductRestock</c> and so on) are the names the API contracts use.
/// </remarks>
public static class SocialDraftDisplay
{
    /// <summary>The Facebook channel name, also the route value when lower-cased.</summary>
    public const string FacebookChannel = "Facebook";

    /// <summary>The Instagram channel name, also the route value when lower-cased.</summary>
    public const string InstagramChannel = "Instagram";

    /// <summary>The channel status for a post that is still being prepared.</summary>
    public const string StatusDraft = "Draft";

    /// <summary>The channel status for a post scheduled in Meta Business Suite.</summary>
    public const string StatusScheduled = "Scheduled";

    /// <summary>The channel status for a post that is live.</summary>
    public const string StatusPublished = "Published";

    /// <summary>The list filter that shows every draft.</summary>
    public const string FilterAll = "all";

    /// <summary>The list filter for drafts where at least one channel is still Draft.</summary>
    public const string FilterNeedsAction = "needs-action";

    /// <summary>The list filter for drafts where both channels are Published.</summary>
    public const string FilterDone = "done";

    /// <summary>The source kind for an event.</summary>
    public const string SourceEvent = "Event";

    /// <summary>The source kind for a product.</summary>
    public const string SourceProduct = "Product";

    /// <summary>The source kind for a variant.</summary>
    public const string SourceVariant = "Variant";

    /// <summary>The source kind for a workshop batch.</summary>
    public const string SourceBatch = "Batch";

    /// <summary>The template for announcing a market or event.</summary>
    public const string TemplateMarketAnnouncement = "MarketAnnouncement";

    /// <summary>The template for a restock or product spotlight.</summary>
    public const string TemplateProductRestock = "ProductRestock";

    /// <summary>The template for a workshop progress post.</summary>
    public const string TemplateBehindTheScenes = "BehindTheScenes";

    /// <summary>The longest Instagram caption, in characters, before Instagram cuts it off.</summary>
    public const int InstagramMaxCharacters = 2200;

    /// <summary>The most hashtags Instagram allows in one caption.</summary>
    public const int InstagramMaxHashtags = 30;

    /// <summary>The most photos one draft can hold.</summary>
    public const int MaxPhotos = 10;

    /// <summary>The Meta Business Suite post composer.</summary>
    public const string BusinessSuiteUrl = "https://business.facebook.com/latest/composer";

    /// <summary>Gets the owner-facing name of a template.</summary>
    /// <param name="template">The template wire value.</param>
    /// <returns>The display name, or the input when it is not recognised.</returns>
    public static string TemplateName(string template) => template switch
    {
        TemplateMarketAnnouncement => "Market Announcement",
        TemplateProductRestock => "Product Restock",
        TemplateBehindTheScenes => "Behind the Scenes",
        _ => template,
    };

    /// <summary>Gets the owner-facing name of a source kind.</summary>
    /// <param name="sourceType">The source kind wire value.</param>
    /// <returns>The display name, or the input when it is not recognised.</returns>
    public static string SourceTypeName(string sourceType) => sourceType switch
    {
        SourceEvent => "Event",
        SourceProduct => "Product",
        SourceVariant => "Variant",
        SourceBatch => "Workshop batch",
        _ => sourceType,
    };

    /// <summary>Gets a one-line explanation of what a template writes, for the create page.</summary>
    /// <param name="template">The template wire value.</param>
    /// <returns>The description.</returns>
    public static string TemplateDescription(string template) => template switch
    {
        TemplateMarketAnnouncement => "Tells people where and when you will be selling.",
        TemplateProductRestock => "Announces a product is back in stock, or features it when stock cannot be confirmed.",
        TemplateBehindTheScenes => "Shares what is happening in the workshop.",
        _ => string.Empty,
    };

    /// <summary>Gets the templates that fit a source kind.</summary>
    /// <param name="sourceType">The source kind wire value.</param>
    /// <returns>An event gets Market Announcement; a product, variant or batch gets Product Restock and Behind the Scenes; anything else gets none.</returns>
    public static IReadOnlyList<string> CompatibleTemplates(string? sourceType) => sourceType switch
    {
        SourceEvent => [TemplateMarketAnnouncement],
        SourceProduct or SourceVariant or SourceBatch => [TemplateProductRestock, TemplateBehindTheScenes],
        _ => [],
    };

    /// <summary>Gets whether a source kind is one the planner knows.</summary>
    /// <param name="sourceType">The source kind wire value.</param>
    /// <returns><see langword="true"/> for Event, Product, Variant and Batch.</returns>
    public static bool IsKnownSourceType(string? sourceType) => CompatibleTemplates(sourceType).Count > 0;

    /// <summary>Gets the badge for a channel status. The text always carries the meaning, so colour is never the only cue.</summary>
    /// <param name="status">The status wire value.</param>
    /// <returns>Draft is a warning (action is needed), Scheduled is informational, Published is a success.</returns>
    public static StatusBadgeModel StatusBadge(string status) => status switch
    {
        StatusDraft => new StatusBadgeModel(StatusDraft, Tone.Warning),
        StatusScheduled => new StatusBadgeModel(StatusScheduled, Tone.Info),
        StatusPublished => new StatusBadgeModel(StatusPublished, Tone.Success),
        _ => new StatusBadgeModel(status, Tone.Neutral),
    };

    /// <summary>Gets the plain-language label of an availability state.</summary>
    /// <param name="availability">The state wire value: Available, OutOfStock, Stale or Unknown.</param>
    /// <returns>The label and tone.</returns>
    public static StatusBadgeModel AvailabilityBadge(string availability) => availability switch
    {
        "Available" => new StatusBadgeModel("Available", Tone.Success),
        "OutOfStock" => new StatusBadgeModel("Out of stock", Tone.Danger),
        "Stale" => new StatusBadgeModel("Stock data is out of date", Tone.Warning),
        "Unknown" => new StatusBadgeModel("Stock unknown", Tone.Warning),
        _ => new StatusBadgeModel(availability, Tone.Neutral),
    };

    /// <summary>Gets the owner-facing name of a list filter.</summary>
    /// <param name="filter">The filter wire value.</param>
    /// <returns>The display name.</returns>
    public static string FilterName(string filter) => filter switch
    {
        FilterNeedsAction => "Needs action",
        FilterDone => "Done",
        _ => "All",
    };

    /// <summary>Counts the hashtags in a caption.</summary>
    /// <param name="caption">The caption text.</param>
    /// <returns>
    /// The number of <c>#</c> signs that start a tag: one at the start or after a character that is not a letter, digit
    /// or underscore, followed by at least one letter, digit or underscore.
    /// </returns>
    public static int CountHashtags(string? caption)
    {
        if (string.IsNullOrEmpty(caption))
        {
            return 0;
        }

        int count = 0;
        for (int index = 0; index < caption.Length - 1; index++)
        {
            if (caption[index] != '#' || !IsTagCharacter(caption[index + 1]))
            {
                continue;
            }

            if (index == 0 || !IsTagCharacter(caption[index - 1]))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Describes how an Instagram caption exceeds Instagram's limits.</summary>
    /// <param name="caption">The caption text.</param>
    /// <returns>One note per limit that is passed; empty when the caption fits.</returns>
    public static IReadOnlyList<string> InstagramNotes(string? caption)
    {
        var notes = new List<string>();
        if ((caption?.Length ?? 0) > InstagramMaxCharacters)
        {
            notes.Add($"This caption is over Instagram's {InstagramMaxCharacters:N0} character limit.");
        }

        if (CountHashtags(caption) > InstagramMaxHashtags)
        {
            notes.Add($"This caption has more than Instagram's {InstagramMaxHashtags} hashtag limit.");
        }

        return notes;
    }

    private static bool IsTagCharacter(char value) => char.IsLetterOrDigit(value) || value == '_';
}
