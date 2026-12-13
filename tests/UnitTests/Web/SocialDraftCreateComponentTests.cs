using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Marketing;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Marketing;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Component tests for the create page (requirements 3.2, 3.3 and 5.6).</summary>
public sealed class SocialDraftCreateComponentTests : IDisposable
{
    private static readonly Guid s_sourceId = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid s_variantA = Guid.Parse("eeeeeeee-0000-0000-0000-00000000000a");
    private static readonly Guid s_variantB = Guid.Parse("eeeeeeee-0000-0000-0000-00000000000b");

    private readonly BunitContext _context = new();
    private readonly FakeSocialDraftApiClient _drafts = new();
    private readonly FakeSocialDeviceTools _device = new();
    private readonly SocialPlannerTestSupport.FakeCatalogApi _catalog = new();

    public SocialDraftCreateComponentTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        SocialPlannerTestSupport.Register(_context, "Owner", _drafts, _device, _catalog);
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Render_Event_OffersOnlyMarketAnnouncementAndPreviewsItAsync()
    {
        _drafts.PreviewResult = ApiResult.Success(Preview("We'll be at Spring Market!", "We'll be at Spring Market! #handmade"));

        IRenderedComponent<SocialDraftCreate> page = RenderFor("Event");

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.PreviewCalls), TimeSpan.FromSeconds(5));
        Assert.Contains("Market Announcement", page.Find("label[for='template-MarketAnnouncement']").TextContent, StringComparison.Ordinal);
        Assert.Single(page.FindAll("input[name='social-template']"));
        Assert.Equal("MarketAnnouncement", _drafts.PreviewCalls[0].Template);
        Assert.Equal("Event", _drafts.PreviewCalls[0].SourceType);
        Assert.Null(_drafts.PreviewCalls[0].VariantId);
        await page.WaitForAssertionAsync(() => Assert.Contains("We'll be at Spring Market!", page.Find("#preview-facebook").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("Variant")]
    [InlineData("Batch")]
    public async Task Render_VariantOrBatch_OffersRestockAndBehindTheScenesWithoutAVariantChoiceAsync(string sourceType)
    {
        IRenderedComponent<SocialDraftCreate> page = RenderFor(sourceType);

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.PreviewCalls), TimeSpan.FromSeconds(5));
        Assert.Equal(2, page.FindAll("input[name='social-template']").Count);
        Assert.Empty(page.FindAll("#create-variant"));
        Assert.Null(_drafts.PreviewCalls[0].VariantId);
        Assert.Empty(_catalog.VariantQueries);
    }

    [Fact]
    public async Task Render_ProductRestock_RequiresAVariantBeforePreviewOrCreateAsync()
    {
        _catalog.Variants = [Variant(s_variantA, "Small", "SKU-A"), Variant(s_variantB, null, "SKU-B"), Variant(Guid.NewGuid(), "Retired", "SKU-C", isActive: false)];

        IRenderedComponent<SocialDraftCreate> page = RenderFor("Product");

        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("#create-variant")), TimeSpan.FromSeconds(5));
        await page.WaitForAssertionAsync(() => Assert.Equal(3, page.FindAll("#create-variant option").Count), TimeSpan.FromSeconds(5));
        Assert.Equal(s_sourceId, _catalog.VariantQueries[0].ProductId);
        Assert.False(_catalog.VariantQueries[0].IncludeArchived);
        Assert.Contains(page.FindAll("#create-variant option"), option => option.TextContent == "SKU-B");
        Assert.DoesNotContain(page.FindAll("#create-variant option"), option => option.TextContent == "Retired");
        Assert.Empty(_drafts.PreviewCalls);
        Assert.True(page.Find("#create-draft").HasAttribute("disabled"));
    }

    [Fact]
    public async Task ChooseVariant_ProductRestock_PreviewsWithVariantAndShowsAvailabilityAndWarningAsync()
    {
        _catalog.Variants = [Variant(s_variantA, "Small", "SKU-A")];
        _drafts.PreviewResult = ApiResult.Success(new SocialDraftPreviewResponse
        {
            FacebookCaption = "Spotlight: Board.",
            InstagramCaption = "Spotlight: Board. #handmade",
            Availability = "OutOfStock",
            Warnings = [SocialPlannerTestSupport.Warning("SpotlightWording", "Out of stock, so a product spotlight was written instead of a restock post.")],
        });
        IRenderedComponent<SocialDraftCreate> page = RenderFor("Product");
        await page.WaitForAssertionAsync(() => Assert.Equal(2, page.FindAll("#create-variant option").Count), TimeSpan.FromSeconds(5));

        page.Find("#create-variant").Change(s_variantA.ToString());

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.PreviewCalls), TimeSpan.FromSeconds(5));
        Assert.Equal(s_variantA, _drafts.PreviewCalls[0].VariantId);
        Assert.Equal("ProductRestock", _drafts.PreviewCalls[0].Template);
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("#create-availability")), TimeSpan.FromSeconds(5));
        Assert.Equal("Out of stock", page.Find("#create-availability-badge").TextContent);
        Assert.Contains("a product spotlight was written", page.Find("#create-warnings").TextContent, StringComparison.Ordinal);
        Assert.False(page.Find("#create-draft").HasAttribute("disabled"));
    }

    [Fact]
    public async Task SelectTemplate_BehindTheScenesForProduct_NeedsNoVariantAsync()
    {
        _catalog.Variants = [Variant(s_variantA, "Small", "SKU-A")];
        IRenderedComponent<SocialDraftCreate> page = RenderFor("Product");
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("#create-variant")), TimeSpan.FromSeconds(5));

        page.Find("#template-BehindTheScenes").Change(true);

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.PreviewCalls), TimeSpan.FromSeconds(5));
        Assert.Equal("BehindTheScenes", _drafts.PreviewCalls[0].Template);
        Assert.Null(_drafts.PreviewCalls[0].VariantId);
        Assert.Empty(page.FindAll("#create-variant"));
    }

    [Fact]
    public async Task Create_Success_SendsTheRequestWithAKeyAndOpensTheEditorAsync()
    {
        Guid newId = Guid.NewGuid();
        _drafts.CreateResult = ApiResult.Success(new SocialDraftCreatedResponse { Id = newId });
        IRenderedComponent<SocialDraftCreate> page = RenderFor("Event");
        await page.WaitForAssertionAsync(() => Assert.False(page.Find("#create-draft").HasAttribute("disabled")), TimeSpan.FromSeconds(5));

        page.Find("#create-draft").Click();

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.CreateCalls), TimeSpan.FromSeconds(5));
        Assert.Equal(s_sourceId, _drafts.CreateCalls[0].Request.SourceId);
        Assert.Equal("key-1", _drafts.CreateCalls[0].IdempotencyKey);
        Assert.EndsWith($"marketing/content-planner/{newId}", _context.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_Fails_ShowsMessageAndRetryReusesTheSameKeyAsync()
    {
        _drafts.CreateResult = ApiResult.Failure<SocialDraftCreatedResponse>(SocialPlannerTestSupport.Error(ApiErrorKind.Connectivity));
        IRenderedComponent<SocialDraftCreate> page = RenderFor("Event");
        await page.WaitForAssertionAsync(() => Assert.False(page.Find("#create-draft").HasAttribute("disabled")), TimeSpan.FromSeconds(5));

        page.Find("#create-draft").Click();
        await page.WaitForAssertionAsync(() => Assert.Contains("Could not reach the server", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        page.Find("#create-draft").Click();

        await page.WaitForAssertionAsync(() => Assert.Equal(2, _drafts.CreateCalls.Count), TimeSpan.FromSeconds(5));
        Assert.Equal(_drafts.CreateCalls[0].IdempotencyKey, _drafts.CreateCalls[1].IdempotencyKey);
    }

    [Fact]
    public async Task Render_NoSource_ExplainsHowToStartAndMakesNoCallsAsync()
    {
        IRenderedComponent<SocialDraftCreate> page = _context.Render<SocialDraftCreate>();

        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("#create-no-source")), TimeSpan.FromSeconds(5));
        Assert.Empty(_drafts.PreviewCalls);
        Assert.Empty(page.FindAll("#create-draft"));
    }

    [Fact]
    public async Task Render_Staff_ShowsAccessMessageAndMakesNoCallsAsync()
    {
        using var staffContext = new BunitContext();
        staffContext.JSInterop.Mode = JSRuntimeMode.Loose;
        var drafts = new FakeSocialDraftApiClient();
        SocialPlannerTestSupport.Register(staffContext, "Staff", drafts, new FakeSocialDeviceTools());

        IRenderedComponent<SocialDraftCreate> page = RenderIn(staffContext, "Event");

        await page.WaitForAssertionAsync(() => Assert.Contains("Owner access required", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Empty(drafts.PreviewCalls);
    }

    private IRenderedComponent<SocialDraftCreate> RenderFor(string sourceType) => RenderIn(_context, sourceType);

    private static IRenderedComponent<SocialDraftCreate> RenderIn(BunitContext context, string sourceType)
    {
        NavigationManager navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameters(
            "marketing/content-planner/new",
            new Dictionary<string, object?> { ["sourceType"] = sourceType, ["sourceId"] = s_sourceId }));
        return context.Render<SocialDraftCreate>();
    }

    private static SocialDraftPreviewResponse Preview(string facebook, string instagram) =>
        new() { FacebookCaption = facebook, InstagramCaption = instagram, Warnings = [] };

    private static VariantResponse Variant(Guid id, string? name, string sku, bool isActive = true) =>
        new()
        {
            VariantId = id,
            ProductId = s_sourceId,
            Sku = sku,
            Name = name,
            TrackingMode = "Quantity",
            UnitOfMeasure = "each",
            Currency = "USD",
            IsActive = isActive,
            ETag = "v1",
        };
}
