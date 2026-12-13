using Bunit;
using PenguinPlank.Web.Pages.Markets;

namespace PenguinPlank.UnitTests.Web;

/// <summary>The Owner-only "Create social draft" entry point on the Event details page (requirements 1.3, 3.1).</summary>
public sealed partial class EventViewsComponentTests
{
    [Fact]
    public async Task EventDetails_Owner_ShowsCreateSocialDraftLinkToTheCreatePageAsync()
    {
        SignIn("Owner");

        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Venue");

        AngleSharp.Dom.IElement link = page.Find("a#create-social-draft");
        Assert.Equal("Create social draft", link.TextContent.Trim());
        Assert.Equal($"marketing/content-planner/new?sourceType=Event&sourceId={s_eventId:D}", link.GetAttribute("href"));
    }

    [Fact]
    public async Task EventDetails_Staff_ShowsNoCreateSocialDraftLinkAsync()
    {
        SignIn("Staff");

        IRenderedComponent<EventDetails> page = RenderDetails();
        await WaitForTextAsync(page, "Venue");

        Assert.Empty(page.FindAll("#create-social-draft"));
        Assert.DoesNotContain("Create social draft", page.Markup, StringComparison.Ordinal);
    }
}
