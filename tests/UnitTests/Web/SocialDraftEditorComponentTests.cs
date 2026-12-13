using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PenguinPlank.Contracts.Marketing;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Marketing;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for the draft editor (requirements 6 to 11): independent captions, saving, refresh, photos,
/// per-channel status, copy and download, warnings and the live region.
/// </summary>
public sealed class SocialDraftEditorComponentTests : IDisposable
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(5);

    private readonly BunitContext _context = new();
    private readonly FakeSocialDraftApiClient _drafts = new();
    private readonly FakeSocialDeviceTools _device = new();

    public SocialDraftEditorComponentTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        SocialPlannerTestSupport.Register(_context, "Owner", _drafts, _device);
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft());
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Render_OpenDraft_ShowsEachCaptionAndStatusSeparatelyAndChangesNothingAsync()
    {
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(
            facebookCaption: "Facebook words", instagramCaption: "Instagram words #tag", facebookStatus: "Scheduled"));

        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        Assert.Equal("Facebook words", page.Find("#facebook-caption").GetAttribute("value"));
        Assert.Equal("Instagram words #tag", page.Find("#instagram-caption").GetAttribute("value"));
        Assert.Equal("Scheduled", page.Find("#facebook-status-badge").TextContent);
        Assert.Equal("Draft", page.Find("#instagram-status-badge").TextContent);
        Assert.Empty(_drafts.UpdateCalls);
        Assert.Empty(_drafts.RefreshCalls);
    }

    [Fact]
    public async Task Render_Staff_ShowsAccessMessageAndReadsNothingAsync()
    {
        using var staffContext = new BunitContext();
        staffContext.JSInterop.Mode = JSRuntimeMode.Loose;
        var drafts = new FakeSocialDraftApiClient();
        SocialPlannerTestSupport.Register(staffContext, "Staff", drafts, new FakeSocialDeviceTools());

        IRenderedComponent<SocialDraftEditor> page = staffContext.Render<SocialDraftEditor>(parameters => parameters
            .Add(component => component.Id, SocialPlannerTestSupport.DraftId));

        await page.WaitForAssertionAsync(() => Assert.Contains("Owner access required", page.Markup, StringComparison.Ordinal), s_wait);
        Assert.Empty(drafts.GetCalls);
    }

    [Fact]
    public async Task Render_DraftNotFound_ShowsMessageAndNoEditorAsync()
    {
        _drafts.GetResult = ApiResult.Failure<SocialDraftResponse>(SocialPlannerTestSupport.Error(ApiErrorKind.NotFound));

        IRenderedComponent<SocialDraftEditor> page = _context.Render<SocialDraftEditor>(parameters => parameters
            .Add(component => component.Id, SocialPlannerTestSupport.DraftId));

        await page.WaitForAssertionAsync(() => Assert.Contains("no longer exists", page.Markup, StringComparison.Ordinal), s_wait);
        Assert.Empty(page.FindAll("#facebook-caption"));
    }

    [Fact]
    public async Task Render_Warnings_ListsEachOneWithoutChangingCaptionsAsync()
    {
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(
            facebookCaption: "Old caption",
            warnings:
            [
                SocialPlannerTestSupport.Warning("EventDateChanged", "The event date changed."),
                SocialPlannerTestSupport.Warning("StorefrontUrlChanged", "The storefront link changed."),
            ]));

        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        IReadOnlyList<IElement> items = page.FindAll("#draft-warnings li");
        Assert.Equal(2, items.Count);
        Assert.Contains("The event date changed.", items[0].TextContent, StringComparison.Ordinal);
        Assert.Equal("Old caption", page.Find("#facebook-caption").GetAttribute("value"));
        Assert.Empty(_drafts.UpdateCalls);
    }

    [Fact]
    public async Task Render_InstagramCaptionPastLimits_ShowsCounterAndNotesButFacebookHasNoneAsync()
    {
        string caption = new string('a', 2201) + string.Concat(Enumerable.Range(0, 31).Select(i => $" #t{i}"));
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(facebookCaption: caption, instagramCaption: caption));

        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        string counter = page.Find("#instagram-counter").TextContent;
        Assert.Contains("of 2,200 characters", counter, StringComparison.Ordinal);
        Assert.Contains("31 of 30 hashtags", counter, StringComparison.Ordinal);
        Assert.Equal(2, page.FindAll("#instagram-counter ~ [data-note='limit']").Count);
        Assert.Contains("characters", page.Find("#facebook-counter").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#facebook-counter ~ [data-note='limit']"));
    }

    [Fact]
    public async Task Typing_Instagram_UpdatesItsCounterWithoutTouchingFacebookAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        page.Find("#instagram-caption").Input("12345");

        Assert.Contains("5 of 2,200", page.Find("#instagram-counter").TextContent, StringComparison.Ordinal);
        Assert.Equal("Facebook text", page.Find("#facebook-caption").GetAttribute("value"));
        Assert.Equal("Unsaved changes", page.Find("#draft-save-state").TextContent);
    }

    [Fact]
    public async Task Blur_EditedCaption_SavesBothCaptionsWithTheETagThenReadsTheNewVersionAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(facebookCaption: "Facebook edited", eTag: "v2"));

        page.Find("#facebook-caption").Input("Facebook edited");
        page.Find("#facebook-caption").Blur();

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.UpdateCalls), s_wait);
        (Guid id, UpdateSocialDraftContract request, string eTag) = _drafts.UpdateCalls[0];
        Assert.Equal(SocialPlannerTestSupport.DraftId, id);
        Assert.Equal("Facebook edited", request.FacebookCaption);
        Assert.Equal("Instagram text", request.InstagramCaption);
        Assert.Equal("v1", eTag);
        await page.WaitForAssertionAsync(() => Assert.Contains("Saved.", page.Find("#draft-result").TextContent, StringComparison.Ordinal), s_wait);
        Assert.Equal(2, _drafts.GetCalls.Count);
        Assert.Equal("All changes saved", page.Find("#draft-save-state").TextContent);
    }

    [Fact]
    public async Task Blur_NothingChanged_DoesNotSaveAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        page.Find("#facebook-caption").Blur();
        page.Find("#instagram-caption").Blur();
        await Task.Delay(50);

        Assert.Empty(_drafts.UpdateCalls);
    }

    [Fact]
    public async Task Save_AfterEditsMadeInBothCaptions_SendsBothAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        page.Find("#facebook-caption").Input("FB new");
        page.Find("#instagram-caption").Input("IG new");
        page.Find("#save-draft").Click();

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.UpdateCalls), s_wait);
        Assert.Equal("FB new", _drafts.UpdateCalls[0].Request.FacebookCaption);
        Assert.Equal("IG new", _drafts.UpdateCalls[0].Request.InstagramCaption);
    }

    [Fact]
    public async Task Save_NothingToSave_AnnouncesSavedWithoutACallAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        page.Find("#save-draft").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("Saved.", page.Find("#draft-result").TextContent, StringComparison.Ordinal), s_wait);
        Assert.Empty(_drafts.UpdateCalls);
    }

    [Fact]
    public async Task ChangeTargetDate_SavesTheDateWithTheCaptionsAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        page.Find("#draft-target-date").Change("2026-12-12");

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.UpdateCalls), s_wait);
        Assert.Equal(new DateOnly(2026, 12, 12), _drafts.UpdateCalls[0].Request.TargetDate);
        Assert.Equal("Facebook text", _drafts.UpdateCalls[0].Request.FacebookCaption);
    }

    [Fact]
    public async Task Save_Fails_ShowsErrorAndKeepsTheEditAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.UpdateResult = ApiResult.Failure(SocialPlannerTestSupport.Error(ApiErrorKind.Connectivity));

        page.Find("#facebook-caption").Input("Keep me");
        page.Find("#save-draft").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("Could not reach the server", page.Find("#draft-result").TextContent, StringComparison.Ordinal), s_wait);
        Assert.Equal("Keep me", page.Find("#facebook-caption").GetAttribute("value"));
        Assert.Equal("Unsaved changes", page.Find("#draft-save-state").TextContent);
    }

    [Fact]
    public async Task Save_StaleVersion_OffersReloadAndDoesNotResubmitAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.UpdateResult = ApiResult.Failure(SocialPlannerTestSupport.Error(ApiErrorKind.StaleVersion));
        page.Find("#facebook-caption").Input("My edit");

        page.Find("#save-draft").Click();
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("#reload-draft")), s_wait);
        page.Find("#facebook-caption").Blur();
        await Task.Delay(50);

        Assert.Single(_drafts.UpdateCalls);
        Assert.Equal("My edit", page.Find("#facebook-caption").GetAttribute("value"));

        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(facebookCaption: "Newer on server", eTag: "v9"));
        page.Find("#reload-draft").Click();

        await page.WaitForAssertionAsync(() => Assert.Equal("Newer on server", page.Find("#facebook-caption").GetAttribute("value")), s_wait);
        Assert.Empty(page.FindAll("#reload-draft"));
    }

    [Fact]
    public async Task Navigate_UnsavedEdits_SavesBeforeLeavingAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        page.Find("#instagram-caption").Input("Unsaved IG");
        NavigationManager navigation = _context.Services.GetRequiredService<NavigationManager>();

        navigation.NavigateTo("marketing/content-planner");

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.UpdateCalls), s_wait);
        Assert.Equal("Unsaved IG", _drafts.UpdateCalls[0].Request.InstagramCaption);
        Assert.EndsWith("marketing/content-planner", navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Navigate_UnsavedEditsAndSaveFails_StaysOnThePageAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.UpdateResult = ApiResult.Failure(SocialPlannerTestSupport.Error(ApiErrorKind.Connectivity));
        page.Find("#instagram-caption").Input("Unsaved IG");
        NavigationManager navigation = _context.Services.GetRequiredService<NavigationManager>();
        string before = navigation.Uri;

        navigation.NavigateTo("marketing/content-planner");

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.UpdateCalls), s_wait);
        Assert.Equal(before, navigation.Uri);
    }

    [Fact]
    public async Task Refresh_ChooseButton_AsksFirstAndChangesNothingUntilConfirmedAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        page.Find("#refresh-details").Click();

        Assert.Contains("Both captions will be replaced", page.Find("#refresh-confirm").TextContent, StringComparison.Ordinal);
        Assert.Empty(_drafts.RefreshCalls);

        page.Find("#refresh-confirm-cancel").Click();

        Assert.Empty(page.FindAll("#refresh-confirm"));
        Assert.Empty(_drafts.RefreshCalls);
    }

    [Fact]
    public async Task Refresh_Confirmed_ReplacesBothCaptionsAndClearsWarningsAsync()
    {
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(
            warnings: [SocialPlannerTestSupport.Warning("EventNameChanged", "The event name changed.")]));
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        page.Find("#facebook-caption").Input("My unsaved words");
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(
            facebookCaption: "Fresh FB", instagramCaption: "Fresh IG", eTag: "v2"));

        page.Find("#refresh-details").Click();
        page.Find("#refresh-confirm-yes").Click();

        await page.WaitForAssertionAsync(() => Assert.Equal("Fresh FB", page.Find("#facebook-caption").GetAttribute("value")), s_wait);
        Assert.Equal("Fresh IG", page.Find("#instagram-caption").GetAttribute("value"));
        Assert.Equal(("aaaaaaaa-1111-0000-0000-000000000001", "v1"), (_drafts.RefreshCalls[0].Id.ToString(), _drafts.RefreshCalls[0].ETag));
        Assert.Empty(page.FindAll("#draft-warnings"));
        Assert.Empty(_drafts.UpdateCalls);
    }

    [Fact]
    public async Task SetStatus_FacebookScheduled_ChangesOnlyFacebookWithTheUrlAndLeavesInstagramAndCaptionsAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(facebookStatus: "Scheduled", eTag: "v2"));
        page.Find("#facebook-post-url").Input("https://facebook.com/post/1");

        page.Find("#facebook-status-scheduled").Click();

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.SetChannelStatusCalls), s_wait);
        (Guid _, string channel, SetSocialChannelStatusContract request, string eTag) = _drafts.SetChannelStatusCalls[0];
        Assert.Equal("facebook", channel);
        Assert.Equal("Scheduled", request.Status);
        Assert.Equal("https://facebook.com/post/1", request.PostUrl);
        Assert.Equal("v1", eTag);
        await page.WaitForAssertionAsync(() => Assert.Equal("Scheduled", page.Find("#facebook-status-badge").TextContent), s_wait);
        Assert.Equal("Draft", page.Find("#instagram-status-badge").TextContent);
        Assert.Equal("Facebook text", page.Find("#facebook-caption").GetAttribute("value"));
        Assert.Equal("Instagram text", page.Find("#instagram-caption").GetAttribute("value"));
        Assert.Empty(_drafts.UpdateCalls);
        Assert.Contains("Facebook marked scheduled.", page.Find("#draft-result").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetStatus_InstagramPublishedWithoutUrl_SendsNoUrlAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        page.Find("#instagram-status-published").Click();

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.SetChannelStatusCalls), s_wait);
        Assert.Equal("instagram", _drafts.SetChannelStatusCalls[0].Channel);
        Assert.Null(_drafts.SetChannelStatusCalls[0].Request.PostUrl);
    }

    [Fact]
    public async Task SetStatus_ServerRejectsUrl_ShowsTheRuleAndKeepsTheStatusAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.SetChannelStatusResult = ApiResult.Failure(
            SocialPlannerTestSupport.Error(ApiErrorKind.Validation, "The post link must be an absolute https URL of at most 2,048 characters."));
        page.Find("#facebook-post-url").Input("http://example.com");

        page.Find("#facebook-status-published").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("absolute https URL", page.Find("#draft-result").TextContent, StringComparison.Ordinal), s_wait);
        Assert.Equal("Draft", page.Find("#facebook-status-badge").TextContent);
    }

    [Fact]
    public async Task Render_PostUrlRecorded_LinksInANewTabWithoutReferrerAsync()
    {
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(
            facebookStatus: "Published", facebookPostUrl: "https://facebook.com/post/9"));

        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        IElement link = page.Find("#facebook-post-link");
        Assert.Equal("https://facebook.com/post/9", link.GetAttribute("href"));
        Assert.Equal("_blank", link.GetAttribute("target"));
        Assert.Contains("noopener", link.GetAttribute("rel"), StringComparison.Ordinal);
        Assert.Contains("noreferrer", link.GetAttribute("rel"), StringComparison.Ordinal);
        Assert.Equal("no-referrer", link.GetAttribute("referrerpolicy"));
    }

    [Fact]
    public async Task Render_StatusButtons_MarkTheCurrentStatusWithAriaPressedAndTextAsync()
    {
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(instagramStatus: "Published"));

        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        Assert.Equal("true", page.Find("#instagram-status-published").GetAttribute("aria-pressed"));
        Assert.Equal("false", page.Find("#instagram-status-draft").GetAttribute("aria-pressed"));
        Assert.Equal("Published", page.Find("#instagram-status-badge").TextContent);
    }

    [Fact]
    public async Task Copy_Facebook_CopiesTheCurrentTextChecksWarningsAndLeavesStatusesAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.WarningsResult = ApiResult.Success<IReadOnlyList<SocialDraftWarningResponse>>(
            [SocialPlannerTestSupport.Warning("AvailabilityChanged", "Stock changed since this draft was written.")]);
        page.Find("#facebook-caption").Input("Edited but not yet saved");

        page.Find("#facebook-copy").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("Facebook caption copied.", page.Find("#draft-result").TextContent, StringComparison.Ordinal), s_wait);
        Assert.Equal(["Edited but not yet saved"], _device.CopiedTexts);
        Assert.Contains("Stock changed since this draft was written.", page.Find("#draft-check-warnings").TextContent, StringComparison.Ordinal);
        Assert.Single(_drafts.WarningsCalls);
        Assert.Empty(_drafts.SetChannelStatusCalls);
        Assert.Equal("Draft", page.Find("#facebook-status-badge").TextContent);
        Assert.Empty(page.FindAll("#facebook-copy-fallback"));
    }

    [Fact]
    public async Task Copy_ClipboardUnavailable_ShowsSelectableTextWithInstructionsAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _device.ClipboardAvailable = false;

        page.Find("#instagram-copy").Click();

        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("#instagram-copy-fallback")), s_wait);
        Assert.Equal("Instagram text", page.Find("#instagram-fallback-text").TextContent);
        Assert.Contains("Press Ctrl+C or long-press to copy.", page.Find("#instagram-copy-fallback").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#facebook-copy-fallback"));
    }

    [Fact]
    public async Task Copy_WarningCheckFails_SaysSoWithoutBlockingTheCopyAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.WarningsResult = ApiResult.Failure<IReadOnlyList<SocialDraftWarningResponse>>(
            SocialPlannerTestSupport.Error(ApiErrorKind.Connectivity));

        page.Find("#facebook-copy").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("could not be re-checked", page.Find("#draft-result").TextContent, StringComparison.Ordinal), s_wait);
        Assert.Single(_device.CopiedTexts);
    }

    [Fact]
    public async Task Render_Photos_ShowsThemInOrderWithMoveRulesAtTheEndsAsync()
    {
        SocialDraftPhotoResponse first = SocialPlannerTestSupport.Photo(1);
        SocialDraftPhotoResponse second = SocialPlannerTestSupport.Photo(2, "Library");
        SocialDraftPhotoResponse third = SocialPlannerTestSupport.Photo(3);
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(photos: [first, second, third]));

        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        IReadOnlyList<IElement> items = page.FindAll("ol li");
        Assert.Equal(3, items.Count);
        Assert.Equal(["1", "2", "3"], items.Select(item => item.GetAttribute("data-position")!).ToArray());
        Assert.Equal($"api/v1/social-drafts/{SocialPlannerTestSupport.DraftId}/photos/{first.Id}/content", items[0].QuerySelector("img")!.GetAttribute("src"));
        Assert.True(page.Find("button[aria-label='Move photo 1 earlier']").HasAttribute("disabled"));
        Assert.True(page.Find("button[aria-label='Move photo 3 later']").HasAttribute("disabled"));
        Assert.False(page.Find("button[aria-label='Move photo 2 later']").HasAttribute("disabled"));
        Assert.Contains("Photos (3 of 10)", page.Find("#photos-heading").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MovePhoto_Later_SavesTheSwappedOrderThenReloadsAsync()
    {
        SocialDraftPhotoResponse first = SocialPlannerTestSupport.Photo(1);
        SocialDraftPhotoResponse second = SocialPlannerTestSupport.Photo(2);
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(photos: [first, second]));
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(photos: [second, first]));

        page.Find("button[aria-label='Move photo 1 later']").Click();

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.ReorderCalls), s_wait);
        Assert.Equal([second.Id, first.Id], _drafts.ReorderCalls[0].PhotoIds);
        await page.WaitForAssertionAsync(() => Assert.Equal(second.Id.ToString(), page.FindAll("ol li")[0].GetAttribute("id")!.Replace("photo-", string.Empty, StringComparison.Ordinal)), s_wait);
        Assert.Empty(_drafts.UpdateCalls);
    }

    [Fact]
    public async Task MovePhoto_ServerSaysPhotosChanged_ShowsMessageAndReloadsAsync()
    {
        SocialDraftPhotoResponse first = SocialPlannerTestSupport.Photo(1);
        SocialDraftPhotoResponse second = SocialPlannerTestSupport.Photo(2);
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(photos: [first, second]));
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.ReorderResult = ApiResult.Failure(SocialPlannerTestSupport.Error(ApiErrorKind.Validation, "The photos changed. Reload the draft."));

        page.Find("button[aria-label='Move photo 1 later']").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("The photos changed. Reload the draft.", page.Find("#draft-result").TextContent, StringComparison.Ordinal), s_wait);
        Assert.Equal(2, _drafts.GetCalls.Count);
    }

    [Fact]
    public async Task RemovePhoto_Clicked_RemovesItFromTheDraftAndSaysTheLibraryIsKeptAsync()
    {
        SocialDraftPhotoResponse only = SocialPlannerTestSupport.Photo(1, "Library");
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(photos: [only]));
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft());

        page.Find("button[aria-label='Remove photo 1 from this draft']").Click();

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.RemovePhotoCalls), s_wait);
        Assert.Equal(only.Id, _drafts.RemovePhotoCalls[0].PhotoId);
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("#photos-empty")), s_wait);
        Assert.Contains("never deletes it from the library", page.Find("#photos-heading").ParentElement!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AddLibraryPhoto_Clicked_AddsItAndShowsItAtTheEndAsync()
    {
        Guid mediaId = Guid.NewGuid();
        _drafts.LibraryPhotosResult = ApiResult.Success<IReadOnlyList<SocialLibraryPhotoResponse>>(
            [new SocialLibraryPhotoResponse { MediaAssetId = mediaId, Caption = "Cutting board", MimeType = "image/jpeg", SizeBytes = 2048 }]);
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("[data-media-asset]")), s_wait);
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(photos: [SocialPlannerTestSupport.Photo(1, "Library")]));

        page.Find("button[aria-label='Add library photo Cutting board to this draft']").Click();

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.AddLibraryPhotoCalls), s_wait);
        Assert.Equal(mediaId, _drafts.AddLibraryPhotoCalls[0].MediaAssetId);
        await page.WaitForAssertionAsync(() => Assert.Single(page.FindAll("ol li")), s_wait);
    }

    [Fact]
    public async Task Render_TenPhotos_DisablesAddingMoreAsync()
    {
        _drafts.LibraryPhotosResult = ApiResult.Success<IReadOnlyList<SocialLibraryPhotoResponse>>(
            [new SocialLibraryPhotoResponse { MediaAssetId = Guid.NewGuid(), Caption = "Extra", MimeType = "image/png", SizeBytes = 10 }]);
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(
            photos: Enumerable.Range(1, 10).Select(order => SocialPlannerTestSupport.Photo(order)).ToList()));

        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("[data-media-asset]")), s_wait);
        Assert.True(page.Find("button[aria-label='Add library photo Extra to this draft']").HasAttribute("disabled"));
        Assert.True(page.Find("#photo-upload").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Upload_SeveralValidPhotos_SendsThemInOneRequestInOrderAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(
            photos: [SocialPlannerTestSupport.Photo(1), SocialPlannerTestSupport.Photo(2)]));

        page.FindComponent<InputFile>().UploadFiles(
            InputFileContent.CreateFromBinary([1, 2, 3], "a.jpg", contentType: "image/jpeg"),
            InputFileContent.CreateFromBinary([4, 5], "b.png", contentType: "image/png"));

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.UploadCalls), s_wait);
        IReadOnlyList<SocialPhotoUpload> files = _drafts.UploadCalls[0].Files;
        Assert.Equal(["a.jpg", "b.png"], files.Select(file => file.FileName).ToArray());
        Assert.Equal([1, 2, 3], files[0].Content);
        await page.WaitForAssertionAsync(() => Assert.Equal(2, page.FindAll("ol li").Count), s_wait);
        Assert.Contains("2 photos added.", page.Find("#draft-result").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Upload_UnsupportedType_IsRejectedWithAMessageAndNotSentAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary([1], "anim.gif", contentType: "image/gif"));

        await page.WaitForAssertionAsync(() => Assert.Contains("anim.gif was not added", page.Find("#draft-result").TextContent, StringComparison.Ordinal), s_wait);
        Assert.Empty(_drafts.UploadCalls);
    }

    [Fact]
    public async Task Upload_OneValidAndOneInvalid_SendsTheValidOneAndNamesTheRejectedAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        page.FindComponent<InputFile>().UploadFiles(
            InputFileContent.CreateFromBinary([1], "ok.webp", contentType: "image/webp"),
            InputFileContent.CreateFromBinary([1], "doc.pdf", contentType: "application/pdf"));

        await page.WaitForAssertionAsync(() => Assert.Single(_drafts.UploadCalls), s_wait);
        Assert.Equal(["ok.webp"], _drafts.UploadCalls[0].Files.Select(file => file.FileName).ToArray());
        await page.WaitForAssertionAsync(() => Assert.Contains("doc.pdf was not added", page.Find("#draft-result").TextContent, StringComparison.Ordinal), s_wait);
    }

    [Fact]
    public async Task Upload_ServerRejects_ShowsTheServerMessageAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.UploadResult = ApiResult.Failure<SocialPhotosUploadedResponse>(
            SocialPlannerTestSupport.Error(ApiErrorKind.Validation, "The file is larger than the image size limit."));

        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary([1], "a.jpg", contentType: "image/jpeg"));

        await page.WaitForAssertionAsync(() => Assert.Contains("larger than the image size limit", page.Find("#draft-result").TextContent, StringComparison.Ordinal), s_wait);
    }

    [Fact]
    public async Task DownloadPhoto_Clicked_SavesTheServerNamedFileChecksWarningsAndLeavesStatusesAsync()
    {
        SocialDraftPhotoResponse photo = SocialPlannerTestSupport.Photo(1);
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(photos: [photo]));
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.PhotoResult = ApiResult.Success(new SocialPhotoDownload("01-spring-market.jpg", [9, 9], "image/jpeg"));
        _drafts.WarningsResult = ApiResult.Success<IReadOnlyList<SocialDraftWarningResponse>>(
            [SocialPlannerTestSupport.Warning("StageChanged", "The workshop stage changed.")]);

        page.Find("button[aria-label='Download photo 1']").Click();

        await page.WaitForAssertionAsync(() => Assert.Single(_device.SavedFiles), s_wait);
        Assert.Equal("01-spring-market.jpg", _device.SavedFiles[0].FileName);
        Assert.Equal((SocialPlannerTestSupport.DraftId, photo.Id, true), _drafts.PhotoCalls[0]);
        await page.WaitForAssertionAsync(() => Assert.Contains("The workshop stage changed.", page.Find("#draft-check-warnings").TextContent, StringComparison.Ordinal), s_wait);
        Assert.Empty(_drafts.SetChannelStatusCalls);
        Assert.Equal("Draft", page.Find("#facebook-status-badge").TextContent);
        Assert.Equal("Draft", page.Find("#instagram-status-badge").TextContent);
    }

    [Fact]
    public async Task DownloadAll_Clicked_SavesTheZipAndLeavesStatusesAsync()
    {
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(photos: [SocialPlannerTestSupport.Photo(1)]));
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _drafts.ZipResult = ApiResult.Success(new SocialPhotoDownload("draft-photos.zip", [1], "application/zip"));

        page.Find("#download-all").Click();

        await page.WaitForAssertionAsync(() => Assert.Single(_device.SavedFiles), s_wait);
        Assert.Equal("draft-photos.zip", _device.SavedFiles[0].FileName);
        Assert.Single(_drafts.ZipCalls);
        Assert.Single(_drafts.WarningsCalls);
        Assert.Empty(_drafts.SetChannelStatusCalls);
    }

    [Fact]
    public async Task DownloadPhoto_BrowserCannotSave_ShowsAnErrorAsync()
    {
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(photos: [SocialPlannerTestSupport.Photo(1)]));
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();
        _device.SaveFailure = new JSException("blocked");

        page.Find("button[aria-label='Download photo 1']").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("could not save the file", page.Find("#draft-result").TextContent, StringComparison.Ordinal), s_wait);
    }

    [Fact]
    public async Task Render_Editor_LinksToMetaBusinessSuiteInANewTabAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        IElement link = page.Find("#open-business-suite");

        Assert.Equal("https://business.facebook.com/latest/composer", link.GetAttribute("href"));
        Assert.Equal("_blank", link.GetAttribute("target"));
        Assert.Contains("noopener", link.GetAttribute("rel"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_Editor_AnnouncesResultsInAPoliteLiveRegionAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        IElement region = page.Find("#draft-result");

        Assert.Equal("status", region.GetAttribute("role"));
        Assert.Equal("polite", region.GetAttribute("aria-live"));
    }

    [Fact]
    public async Task Render_Editor_GivesEveryButtonATouchTargetAsync()
    {
        _drafts.GetResult = ApiResult.Success(SocialPlannerTestSupport.Draft(photos: [SocialPlannerTestSupport.Photo(1)]));
        IRenderedComponent<SocialDraftEditor> page = await RenderEditorAsync();

        IEnumerable<IElement> buttons = page.FindAll("button");

        Assert.All(buttons, button => Assert.Contains("touch-target", button.ClassList));
    }

    private async Task<IRenderedComponent<SocialDraftEditor>> RenderEditorAsync()
    {
        IRenderedComponent<SocialDraftEditor> page = _context.Render<SocialDraftEditor>(parameters => parameters
            .Add(component => component.Id, SocialPlannerTestSupport.DraftId));
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("#facebook-caption")), s_wait);
        return page;
    }
}
