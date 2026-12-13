using AngleSharp.Dom;
using Bunit;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Marketing;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Marketing;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Component tests for the Content Planner list (requirement 2).</summary>
public sealed class ContentPlannerListComponentTests : IDisposable
{
    private readonly BunitContext _context = new();
    private readonly FakeSocialDraftApiClient _drafts = new();
    private readonly FakeSocialDeviceTools _device = new();

    public ContentPlannerListComponentTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Render_Owner_ShowsSourceTypeTemplateDateAndBothStatusBadgesAsync()
    {
        Register("Owner");
        _drafts.ListResult = Page(
            Item("Spring Market", "Event", "MarketAnnouncement", new DateOnly(2026, 12, 12), "Scheduled", "Draft"));

        IRenderedComponent<ContentPlannerList> page = _context.Render<ContentPlannerList>();

        await page.WaitForAssertionAsync(() => Assert.Contains("Spring Market", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        IElement row = page.Find("tbody tr");
        Assert.Contains("Event", row.TextContent, StringComparison.Ordinal);
        Assert.Contains("Market Announcement", row.TextContent, StringComparison.Ordinal);
        Assert.Contains("Sat, Dec 12, 2026", row.TextContent, StringComparison.Ordinal);
        Assert.Equal("Scheduled", row.QuerySelector("td[data-label='Facebook'] .badge")!.TextContent);
        Assert.Equal("Draft", row.QuerySelector("td[data-label='Instagram'] .badge")!.TextContent);
        Assert.Equal("Facebook: Scheduled", row.QuerySelector("td[data-label='Facebook'] .badge")!.GetAttribute("aria-label"));
    }

    [Fact]
    public async Task Render_DraftWithoutDate_ShowsNoDateAndKeepsServerOrderAsync()
    {
        Register("Owner");
        _drafts.ListResult = Page(
            Item("First", "Product", "ProductRestock", new DateOnly(2026, 1, 5), "Draft", "Draft"),
            Item("Second", "Batch", "BehindTheScenes", null, "Published", "Published"));

        IRenderedComponent<ContentPlannerList> page = _context.Render<ContentPlannerList>();

        await page.WaitForAssertionAsync(() => Assert.Equal(2, page.FindAll("tbody tr").Count), TimeSpan.FromSeconds(5));
        IReadOnlyList<IElement> rows = page.FindAll("tbody tr");
        Assert.Contains("First", rows[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("No date", rows[1].TextContent, StringComparison.Ordinal);
        Assert.Contains("Workshop batch", rows[1].TextContent, StringComparison.Ordinal);
        Assert.Contains("href=\"marketing/content-planner/", rows[0].InnerHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_NoDrafts_ExplainsDraftsComeFromASourceAsync()
    {
        Register("Owner");

        IRenderedComponent<ContentPlannerList> page = _context.Render<ContentPlannerList>();

        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("#drafts-empty")), TimeSpan.FromSeconds(5));
        string text = page.Find("#drafts-empty").TextContent;
        Assert.Contains("event, product, variant or workshop batch", text, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("table"));
    }

    [Fact]
    public async Task Render_Staff_ShowsAccessMessageAndReadsNothingAsync()
    {
        Register("Staff");

        IRenderedComponent<ContentPlannerList> page = _context.Render<ContentPlannerList>();

        await page.WaitForAssertionAsync(() => Assert.Contains("Owner access required", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Empty(_drafts.ListCalls);
    }

    [Fact]
    public async Task FilterChange_NeedsAction_RequestsFirstPageWithThatFilterAsync()
    {
        Register("Owner");
        IRenderedComponent<ContentPlannerList> page = _context.Render<ContentPlannerList>();
        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.ListCalls), TimeSpan.FromSeconds(5));

        page.Find("#draft-status-filter").Change("needs-action");

        await page.WaitForAssertionAsync(() => Assert.Equal(2, _drafts.ListCalls.Count), TimeSpan.FromSeconds(5));
        Assert.Equal("needs-action", _drafts.ListCalls[^1].Status);
        Assert.Equal(1, _drafts.ListCalls[^1].Paging!.Page);
    }

    [Fact]
    public async Task FilterChange_NoMatches_SaysNoDraftsMatchAsync()
    {
        Register("Owner");
        IRenderedComponent<ContentPlannerList> page = _context.Render<ContentPlannerList>();
        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.ListCalls), TimeSpan.FromSeconds(5));

        page.Find("#draft-status-filter").Change("done");

        await page.WaitForAssertionAsync(() => Assert.Contains("No drafts match this filter.", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task NextPage_MoreResults_RequestsPageTwoAsync()
    {
        Register("Owner");
        _drafts.ListResult = ApiResult.Success(new PagedResponse<SocialDraftListItemResponse>
        {
            Items = [Item("One", "Event", "MarketAnnouncement", null, "Draft", "Draft")],
            PageNumber = 1,
            PageSize = 25,
            TotalCount = 40,
        });
        IRenderedComponent<ContentPlannerList> page = _context.Render<ContentPlannerList>();
        await page.WaitForAssertionAsync(() => Assert.Contains("One", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));

        page.FindAll("nav button").Single(button => button.TextContent == "Next page").Click();

        await page.WaitForAssertionAsync(() => Assert.Equal(2, _drafts.ListCalls.Count), TimeSpan.FromSeconds(5));
        Assert.Equal(2, _drafts.ListCalls[^1].Paging!.Page);
    }

    [Fact]
    public async Task Render_ListFails_ShowsErrorWithTryAgainAsync()
    {
        Register("Owner");
        _drafts.ListResult = ApiResult.Failure<PagedResponse<SocialDraftListItemResponse>>(
            SocialPlannerTestSupport.Error(ApiErrorKind.Connectivity));

        IRenderedComponent<ContentPlannerList> page = _context.Render<ContentPlannerList>();

        await page.WaitForAssertionAsync(() => Assert.Contains("Could not reach the server", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Contains("Try again", page.Markup, StringComparison.Ordinal);
    }

    private void Register(string role) => SocialPlannerTestSupport.Register(_context, role, _drafts, _device);

    private static ApiResult<PagedResponse<SocialDraftListItemResponse>> Page(params SocialDraftListItemResponse[] items) =>
        ApiResult.Success(new PagedResponse<SocialDraftListItemResponse>
        {
            Items = items,
            PageNumber = 1,
            PageSize = 25,
            TotalCount = items.Length,
        });

    private static SocialDraftListItemResponse Item(
        string label,
        string sourceType,
        string template,
        DateOnly? date,
        string facebook,
        string instagram) =>
        new()
        {
            Id = Guid.NewGuid(),
            SourceType = sourceType,
            SourceLabel = label,
            Template = template,
            TargetDate = date,
            FacebookStatus = facebook,
            InstagramStatus = instagram,
        };
}
