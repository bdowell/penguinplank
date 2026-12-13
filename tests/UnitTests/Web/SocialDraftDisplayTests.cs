using PenguinPlank.Web.Emphasis;
using PenguinPlank.Web.Marketing;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Tests the pure display and photo rules the social planner pages use.</summary>
public sealed class SocialDraftDisplayTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("No tags here", 0)]
    [InlineData("#handmade #woodworking", 2)]
    [InlineData("Line one\n#a\n#b #c", 3)]
    [InlineData("issue #", 0)]
    [InlineData("email me@home#tag", 0)]
    [InlineData("##double", 1)]
    public void CountHashtags_Caption_CountsOnlyTags(string? caption, int expected)
    {
        Assert.Equal(expected, SocialDraftDisplay.CountHashtags(caption));
    }

    [Fact]
    public void InstagramNotes_PastBothLimits_ReturnsTwoNotes()
    {
        string caption = new string('a', SocialDraftDisplay.InstagramMaxCharacters + 1) + string.Concat(Enumerable.Range(0, 31).Select(i => $" #t{i}"));

        IReadOnlyList<string> notes = SocialDraftDisplay.InstagramNotes(caption);

        Assert.Equal(2, notes.Count);
        Assert.Contains("2,200", notes[0], StringComparison.Ordinal);
        Assert.Contains("30", notes[1], StringComparison.Ordinal);
    }

    [Fact]
    public void InstagramNotes_AtTheLimits_ReturnsNothing()
    {
        string caption = new('a', SocialDraftDisplay.InstagramMaxCharacters);

        Assert.Empty(SocialDraftDisplay.InstagramNotes(caption));
    }

    [Theory]
    [InlineData("Event", "MarketAnnouncement")]
    [InlineData("Product", "ProductRestock,BehindTheScenes")]
    [InlineData("Variant", "ProductRestock,BehindTheScenes")]
    [InlineData("Batch", "ProductRestock,BehindTheScenes")]
    [InlineData("Order", "")]
    [InlineData(null, "")]
    public void CompatibleTemplates_SourceType_ListsTheTemplatesThatFit(string? sourceType, string expected)
    {
        string actual = string.Join(',', SocialDraftDisplay.CompatibleTemplates(sourceType));

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("Draft", Tone.Warning)]
    [InlineData("Scheduled", Tone.Info)]
    [InlineData("Published", Tone.Success)]
    public void StatusBadge_Status_ShowsTheStatusTextWithATone(string status, Tone tone)
    {
        StatusBadgeModel badge = SocialDraftDisplay.StatusBadge(status);

        Assert.Equal(status, badge.Text);
        Assert.Equal(tone, badge.Tone);
    }

    [Theory]
    [InlineData("photo.jpg", "image/jpeg", 100L, null)]
    [InlineData("photo.png", "image/png", 100L, null)]
    [InlineData("photo.webp", "IMAGE/WEBP", 100L, null)]
    public void Validate_AllowedPhoto_ReturnsNoProblem(string name, string contentType, long size, string? expected)
    {
        Assert.Equal(expected, SocialPhotoRules.Validate(name, contentType, size));
    }

    [Theory]
    [InlineData("anim.gif", "image/gif", 100L, "JPEG, PNG or WebP")]
    [InlineData("notes.pdf", "application/pdf", 100L, "JPEG, PNG or WebP")]
    [InlineData("empty.jpg", "image/jpeg", 0L, "empty")]
    [InlineData("huge.jpg", "image/jpeg", 20L * 1024 * 1024 + 1, "20 MB")]
    public void Validate_RejectedPhoto_NamesTheFileAndTheReason(string name, string contentType, long size, string reason)
    {
        string? problem = SocialPhotoRules.Validate(name, contentType, size);

        Assert.NotNull(problem);
        Assert.Contains(name, problem, StringComparison.Ordinal);
        Assert.Contains(reason, problem, StringComparison.Ordinal);
    }
}
