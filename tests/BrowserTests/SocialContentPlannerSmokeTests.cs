using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using BrowserTests.Hosting;
using Microsoft.Playwright;

namespace BrowserTests;

/// <summary>
/// The social content planner's acceptance scenarios end to end in a phone-sized (390 px) viewport: an event draft with
/// two photos and independent captions, a wholesale batch draft that carries nothing private, the restock wording for
/// fresh, empty and unconfirmed stock, and the whole create, edit, copy and download flow without sideways scrolling
/// (requirements 1.2, 5.4, 5.5, 6.6, 7.2, 8.1, 8.5, 9.4, 11.1, 12.3).
/// </summary>
/// <remarks>
/// Source records are arranged through the API or, where no public API creates them (a wholesale batch, Shopify stock),
/// directly in the isolated test database. Every step of the scenarios themselves is made through the browser UI.
/// </remarks>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class SocialContentPlannerSmokeTests
{
    private const int PhoneViewportWidth = 390;
    private const int PhoneViewportHeight = 844;
    private const string StaffPassword = "Staff!Browser#2025";
    private const string PlannerRoute = "marketing/content-planner";
    private const double MinimumTouchTargetPixels = 44;
    private const byte FirstPhotoFill = 0x11;
    private const byte SecondPhotoFill = 0x22;
    private const string PhotoListSelector = "ol[aria-label='Photos in post order'] > li";

    private static readonly byte[] s_pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

    private readonly BrowserWorkflowFixture _fixture;

    public SocialContentPlannerSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task EventDraft_TwoPhotosAndSeparateCaptions_PersistAfterReloadAndStatusesStayIndependentAsync()
    {
        // Arrange: an event, and the Owner signed in on a phone-sized screen with clipboard access.
        string eventName = Unique("Harbor market");
        Guid eventId = await _fixture.Seed.CreateEventAsync(eventName);
        await using IBrowserContext context = await NewOwnerContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act 1: create the draft from the event page.
        await page.GotoAsync($"{_fixture.BaseUrl}/events/{eventId}");
        await page.Locator("#create-social-draft").ClickAsync();
        await Assertions.Expect(page.Locator("#preview-facebook")).ToContainTextAsync(eventName);
        await AssertNoHorizontalScrollAsync(page);
        await page.Locator("#create-draft").ClickAsync();
        await Assertions.Expect(page.Locator("#draft-heading")).ToHaveTextAsync(eventName);
        Guid draftId = DraftIdFromUrl(page);
        await Assertions.Expect(page.Locator("#facebook-caption")).ToHaveValueAsync(new Regex(Regex.Escape(eventName)));
        string instagramBefore = await page.Locator("#instagram-caption").InputValueAsync();

        // Act 2: add two photos from the device.
        await page.Locator("#photo-upload").SetInputFilesAsync(
        [
            Photo("first.png", FirstPhotoFill),
            Photo("second.png", SecondPhotoFill),
        ]);
        await Assertions.Expect(page.Locator(PhotoListSelector)).ToHaveCountAsync(2);

        string[] uploadedOrder = await PhotoIdsAsync(page);
        Assert.Equal(2, uploadedOrder.Length);
        await AssertNoHorizontalScrollAsync(page);

        // Act 3: edit the two captions separately. Editing one leaves the other as it was.
        string facebookText = $"Facebook only: find us at {eventName} and say hello.";
        string instagramText = $"Instagram only: {eventName} is on! #handmade";
        await page.Locator("#facebook-caption").FillAsync(facebookText);
        await page.Locator("#facebook-caption").BlurAsync();
        await Assertions.Expect(page.Locator("#draft-save-state")).ToHaveTextAsync("All changes saved");
        await Assertions.Expect(page.Locator("#instagram-caption")).ToHaveValueAsync(instagramBefore);
        await page.Locator("#instagram-caption").FillAsync(instagramText);
        await Assertions.Expect(page.Locator("#facebook-caption")).ToHaveValueAsync(facebookText);
        await page.Locator("#save-draft").ClickAsync();
        await Assertions.Expect(page.Locator("#draft-result")).ToContainTextAsync("Saved.");
        await Assertions.Expect(page.Locator("#draft-save-state")).ToHaveTextAsync("All changes saved");

        // Act 4: move the second photo first.
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Move photo 2 earlier", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#draft-result")).ToContainTextAsync("Photo moved to position 1.");

        // Assert 1: after a reload the captions and the photo order are what the Owner left.
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#draft-heading")).ToHaveTextAsync(eventName);
        await Assertions.Expect(page.Locator("#facebook-caption")).ToHaveValueAsync(facebookText);
        await Assertions.Expect(page.Locator("#instagram-caption")).ToHaveValueAsync(instagramText);
        await Assertions.Expect(page.Locator(PhotoListSelector)).ToHaveCountAsync(2);
        string[] reloadedOrder = await PhotoIdsAsync(page);
        Assert.Equal([uploadedOrder[1], uploadedOrder[0]], reloadedOrder);
        byte[] firstPhoto = await _fixture.Seed.GetSocialPhotoBytesAsync(draftId, Guid.Parse(reloadedOrder[0]));
        Assert.Equal(SecondPhotoFill, firstPhoto[^1]);
        await AssertNoHorizontalScrollAsync(page);
        await AssertTouchTargetAsync(page.Locator("#save-draft"));
        await AssertTouchTargetAsync(page.Locator("#facebook-copy"));
        await AssertTouchTargetAsync(page.Locator("#facebook-status-scheduled"));
        await AssertTouchTargetAsync(page.Locator("#download-all"));

        // Act 5: record Facebook as scheduled by hand.
        await page.Locator("#facebook-status-scheduled").ClickAsync();
        await Assertions.Expect(page.Locator("#draft-result")).ToContainTextAsync("Facebook marked scheduled.");

        // Assert 2: Facebook is Scheduled, Instagram is still Draft, and neither caption nor photo changed.
        await Assertions.Expect(page.Locator("#facebook-status-badge")).ToContainTextAsync("Scheduled");
        await Assertions.Expect(page.Locator("#instagram-status-badge")).ToContainTextAsync("Draft");
        await AssertDraftAsync(draftId, "Scheduled", "Draft", facebookText, instagramText, reloadedOrder);

        // Act 6: copy a caption and download photos. Neither may change a status.
        await page.Locator("#facebook-copy").ClickAsync();
        await Assertions.Expect(page.Locator("#draft-result")).ToContainTextAsync("Facebook caption copied.");
        Assert.Equal(facebookText, await page.EvaluateAsync<string>("() => navigator.clipboard.readText()"));
        IDownload photoDownload = await page.RunAndWaitForDownloadAsync(
            () => page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Download photo 1", Exact = true }).ClickAsync());
        Assert.StartsWith("01-", photoDownload.SuggestedFilename, StringComparison.Ordinal);
        IDownload zipDownload = await page.RunAndWaitForDownloadAsync(
            () => page.Locator("#download-all").ClickAsync());
        Assert.EndsWith(".zip", zipDownload.SuggestedFilename, StringComparison.Ordinal);
        await Assertions.Expect(page.Locator("#draft-result")).ToContainTextAsync("Downloaded all photos in order.");

        // Assert 3: the statuses, captions and photo order are unchanged and the page still fits the screen.
        await AssertDraftAsync(draftId, "Scheduled", "Draft", facebookText, instagramText, reloadedOrder);
        await AssertNoHorizontalScrollAsync(page);
    }

    [Fact]
    public async Task WholesaleBatchDraft_BehindTheScenes_ShowsNothingPrivateAndBlocksStaffAsync()
    {
        // Arrange: a wholesale batch carrying a buyer, an order, costs, notes and an attachment, and a Staff account.
        Guid batchId = await new SocialBrowserSeeder(_fixture.Api.ConnectionString).SeedWholesaleBatchAsync();
        string staffEmail = $"s{Guid.NewGuid().ToString("N")[..6]}@pp.test";
        await _fixture.Seed.CreateStaffAsync(staffEmail, StaffPassword);
        await using IBrowserContext ownerContext = await NewOwnerContextAsync();
        IPage page = await ownerContext.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        var seen = new List<string>();

        // Act 1: create a Behind the Scenes draft from the batch.
        await page.GotoAsync($"{_fixture.BaseUrl}/{PlannerRoute}/new?sourceType=Batch&sourceId={batchId}");
        await page.Locator("#template-BehindTheScenes").CheckAsync();
        await Assertions.Expect(page.Locator("#preview-facebook")).ToContainTextAsync(SocialBrowserSeeder.BatchProductName);
        seen.Add(await SectionTextAsync(page, "create-heading"));
        await AssertNoHorizontalScrollAsync(page);
        await page.Locator("#create-draft").ClickAsync();
        await Assertions.Expect(page.Locator("#draft-heading")).ToBeVisibleAsync();
        Guid draftId = DraftIdFromUrl(page);
        await Assertions.Expect(page.Locator("#facebook-caption")).ToHaveValueAsync(new Regex(SocialBrowserSeeder.BatchStageName));
        Assert.Contains(SocialBrowserSeeder.BatchProductName, await page.Locator("#facebook-caption").InputValueAsync(), StringComparison.Ordinal);

        // Act 2: add a photo whose file name is private, then copy both captions and download the photo and the zip.
        await page.Locator("#photo-upload").SetInputFilesAsync(
            [Photo("SENTINEL-CLIENT-PHOTO-NAME.png", FirstPhotoFill)]);
        await Assertions.Expect(page.Locator(PhotoListSelector)).ToHaveCountAsync(1);
        await page.Locator("#facebook-copy").ClickAsync();
        await Assertions.Expect(page.Locator("#draft-result")).ToContainTextAsync("Facebook caption copied.");
        seen.Add(await page.EvaluateAsync<string>("() => navigator.clipboard.readText()"));
        await page.Locator("#instagram-copy").ClickAsync();
        await Assertions.Expect(page.Locator("#draft-result")).ToContainTextAsync("Instagram caption copied.");
        seen.Add(await page.EvaluateAsync<string>("() => navigator.clipboard.readText()"));
        IDownload photoDownload = await page.RunAndWaitForDownloadAsync(
            () => page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Download photo 1", Exact = true }).ClickAsync());
        seen.Add(photoDownload.SuggestedFilename);
        IDownload zipDownload = await page.RunAndWaitForDownloadAsync(
            () => page.Locator("#download-all").ClickAsync());
        seen.Add(zipDownload.SuggestedFilename);
        using (ZipArchive archive = ZipFile.OpenRead(await zipDownload.PathAsync() ?? throw new InvalidOperationException("The zip was not saved.")))
        {
            string[] entries = [.. archive.Entries.Select(entry => entry.FullName)];
            Assert.Single(entries);
            Assert.StartsWith("01-", entries[0], StringComparison.Ordinal);
            seen.AddRange(entries);
        }

        seen.Add(await SectionTextAsync(page, "draft-heading"));
        seen.Add(JsonSerializer.Serialize(await _fixture.Seed.GetSocialDraftAsync(draftId)));
        await AssertNoHorizontalScrollAsync(page);

        // Assert 1: no private value is on the page, in the captions, in any file name or in the draft.
        string everything = string.Join('\n', seen);
        Assert.Contains(SocialBrowserSeeder.BatchStageName, everything, StringComparison.Ordinal);
        foreach (string privateText in SocialBrowserSeeder.PrivateTexts)
        {
            Assert.DoesNotContain(privateText, everything, StringComparison.OrdinalIgnoreCase);
        }

        // Act 3 and Assert 2: a Staff member cannot open the page, the API, the photos or the media route.
        string photoId = (await PhotoIdsAsync(page))[0];
        await using IBrowserContext staffContext = await _fixture.NewContextAsync(PhoneViewportWidth, PhoneViewportHeight);
        IPage staffPage = await staffContext.NewPageAsync();
        await _fixture.SignInAsync(staffPage, staffEmail, StaffPassword);
        await staffPage.GotoAsync($"{_fixture.BaseUrl}/{PlannerRoute}/{draftId}");
        await Assertions.Expect(staffPage.GetByText("Only the owner can open this area.")).ToBeVisibleAsync();
        Assert.Equal(0, await staffPage.Locator("#draft-heading").CountAsync());
        await AssertNoHorizontalScrollAsync(staffPage);
        string api = $"{_fixture.BaseUrl}/api/v1/social-drafts/{draftId}";
        Assert.Equal((int)HttpStatusCode.Forbidden, (await staffContext.APIRequest.GetAsync(api)).Status);
        Assert.Equal((int)HttpStatusCode.Forbidden, (await staffContext.APIRequest.GetAsync($"{api}/photos/{photoId}/content")).Status);
        Assert.Equal((int)HttpStatusCode.Forbidden, (await staffContext.APIRequest.GetAsync($"{api}/photos.zip")).Status);
        Assert.Equal(
            (int)HttpStatusCode.NotFound,
            (await staffContext.APIRequest.GetAsync($"{_fixture.BaseUrl}/api/v1/media/{photoId}/content")).Status);
        Assert.Equal(
            (int)HttpStatusCode.NotFound,
            (await staffContext.APIRequest.GetAsync($"{_fixture.BaseUrl}/api/v1/media/{draftId}/content")).Status);
    }

    [Theory]
    [InlineData("fresh", "Available")]
    [InlineData("zero", "Out of stock")]
    [InlineData("stale", "out of date")]
    [InlineData("unknown", "Stock unknown")]
    public async Task ProductRestock_StockState_UsesTheMatchingWordingAsync(string scenario, string expectedBadge)
    {
        // Arrange: a product whose Shopify and workshop stock puts the restock draft in the scenario's state.
        var seeder = new SocialBrowserSeeder(_fixture.Api.ConnectionString);
        SocialBrowserSeeder.RestockProduct seeded = await seeder.SeedRestockProductAsync(scenario, ArrangementFor(scenario));
        try
        {
            await using IBrowserContext context = await NewOwnerContextAsync();
            IPage page = await context.NewPageAsync();
            await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

            // Act: open the create page for the restock template and read the preview before anything is saved.
            await page.GotoAsync(
                $"{_fixture.BaseUrl}/{PlannerRoute}/new?sourceType=Product&sourceId={seeded.ProductId}&variantId={seeded.VariantId}");
            await Assertions.Expect(page.Locator("#template-ProductRestock")).ToBeCheckedAsync();
            await Assertions.Expect(page.Locator("#create-availability-badge")).ToContainTextAsync(expectedBadge);
            await Assertions.Expect(page.Locator("#preview-facebook")).ToContainTextAsync(seeded.ProductName);
            string facebook = await page.Locator("#preview-facebook").TextContentAsync() ?? string.Empty;
            string instagram = await page.Locator("#preview-instagram").TextContentAsync() ?? string.Empty;

            // Assert 1: only fresh sellable stock says "back in stock"; every other state is a spotlight with a warning.
            if (scenario == "fresh")
            {
                Assert.Contains($"Back in stock: {seeded.ProductName}", facebook, StringComparison.Ordinal);
                Assert.Contains("Back in stock", instagram, StringComparison.Ordinal);
                Assert.Equal(0, await page.Locator("#create-warnings").CountAsync());
            }
            else
            {
                await Assertions.Expect(page.Locator("#create-warnings")).ToContainTextAsync("Check:");
                foreach (string caption in new[] { facebook, instagram })
                {
                    Assert.Contains("Spotlight", caption, StringComparison.Ordinal);
                    Assert.DoesNotContain("back in stock", caption, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("restocked", caption, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("available now", caption, StringComparison.OrdinalIgnoreCase);
                }
            }

            await AssertNoHorizontalScrollAsync(page);

            // Assert 2: the saved draft holds exactly the captions the Owner saw.
            await page.Locator("#create-draft").ClickAsync();
            await Assertions.Expect(page.Locator("#draft-heading")).ToHaveTextAsync(seeded.ProductName);
            await Assertions.Expect(page.Locator("#facebook-caption")).ToHaveValueAsync(new Regex(Regex.Escape(seeded.ProductName)));
            Assert.Equal(facebook, await page.Locator("#facebook-caption").InputValueAsync());
            Assert.Equal(instagram, await page.Locator("#instagram-caption").InputValueAsync());
            await AssertNoHorizontalScrollAsync(page);
        }
        finally
        {
            await seeder.UnlinkWorkshopAsync(seeded);
        }
    }

    [Fact]
    public async Task PlannerFlow_CreateEditCopyAndDownload_FitsTheNarrowScreenWithoutSideScrollAsync()
    {
        // Arrange
        string eventName = Unique("Narrow market");
        Guid eventId = await _fixture.Seed.CreateEventAsync(eventName);
        await using IBrowserContext context = await NewOwnerContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);

        // Act 1: create the draft from the event.
        await page.GotoAsync($"{_fixture.BaseUrl}/{PlannerRoute}/new?sourceType=Event&sourceId={eventId}");
        await Assertions.Expect(page.Locator("#preview-instagram")).ToContainTextAsync(eventName);
        await AssertNoHorizontalScrollAsync(page);
        await AssertTouchTargetAsync(page.Locator("#create-draft"));
        await page.Locator("#create-draft").ClickAsync();
        await Assertions.Expect(page.Locator("#draft-heading")).ToHaveTextAsync(eventName);
        Guid draftId = DraftIdFromUrl(page);
        await Assertions.Expect(page.Locator("#instagram-caption")).ToHaveValueAsync(new Regex(Regex.Escape(eventName)));
        await AssertNoHorizontalScrollAsync(page);

        // Act 2: edit the Instagram caption (a long one, to test wrapping), add a photo, copy and download.
        string longCaption = $"{eventName} {string.Join(' ', Enumerable.Repeat("wooden-penguin-planks-and-boards", 12))}";
        await page.Locator("#instagram-caption").FillAsync(longCaption);
        await page.Locator("#save-draft").ClickAsync();
        await Assertions.Expect(page.Locator("#draft-result")).ToContainTextAsync("Saved.");
        await page.Locator("#photo-upload").SetInputFilesAsync([Photo("phone-photo.png", FirstPhotoFill)]);
        await Assertions.Expect(page.Locator(PhotoListSelector)).ToHaveCountAsync(1);
        await page.Locator("#instagram-copy").ClickAsync();
        await Assertions.Expect(page.Locator("#draft-result")).ToContainTextAsync("Instagram caption copied.");
        Assert.Equal(longCaption, await page.EvaluateAsync<string>("() => navigator.clipboard.readText()"));
        IDownload download = await page.RunAndWaitForDownloadAsync(
            () => page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Download photo 1", Exact = true }).ClickAsync());
        Assert.StartsWith("01-", download.SuggestedFilename, StringComparison.Ordinal);
        await Assertions.Expect(page.Locator("#draft-result")).ToContainTextAsync("Downloaded photo 1.");
        await AssertNoHorizontalScrollAsync(page);

        // Assert 1: neither copy nor download changed a status, and the saved caption is the edited one.
        JsonElement draft = await _fixture.Seed.GetSocialDraftAsync(draftId);
        Assert.Equal("Draft", draft.GetProperty("facebook").GetProperty("status").GetString());
        Assert.Equal("Draft", draft.GetProperty("instagram").GetProperty("status").GetString());
        Assert.Equal(longCaption, draft.GetProperty("instagram").GetProperty("caption").GetString());

        // Act 3 and Assert 2: the list shows the draft with both channel badges, and fits the screen.
        await page.GotoAsync($"{_fixture.BaseUrl}/{PlannerRoute}");
        await Assertions.Expect(page.Locator($"#draft-{draftId}")).ToHaveTextAsync(eventName);
        ILocator row = page.Locator("tr").Filter(new LocatorFilterOptions { Has = page.Locator($"#draft-{draftId}") });
        await Assertions.Expect(row.Locator("[aria-label='Facebook: Draft']")).ToHaveTextAsync("Draft");
        await Assertions.Expect(row.Locator("[aria-label='Instagram: Draft']")).ToHaveTextAsync("Draft");
        await AssertNoHorizontalScrollAsync(page);
    }

    private static SocialBrowserSeeder.StockArrangement ArrangementFor(string scenario) => scenario switch
    {
        "fresh" => new SocialBrowserSeeder.StockArrangement(5, TimeSpan.FromHours(1), 5),
        "zero" => new SocialBrowserSeeder.StockArrangement(0, TimeSpan.FromHours(1), 6),
        "stale" => new SocialBrowserSeeder.StockArrangement(9, TimeSpan.FromDays(3), 9),
        "unknown" => new SocialBrowserSeeder.StockArrangement(null, TimeSpan.Zero, 9),
        _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown restock scenario."),
    };

    private static FilePayload Photo(string name, byte fill)
    {
        byte[] bytes = new byte[600];
        Array.Fill(bytes, fill);
        s_pngSignature.CopyTo(bytes, 0);
        return new FilePayload { Name = name, MimeType = "image/png", Buffer = bytes };
    }

    private static Guid DraftIdFromUrl(IPage page) => Guid.Parse(page.Url.TrimEnd('/').Split('/')[^1]);

    private static Task<string[]> PhotoIdsAsync(IPage page) =>
        page.EvaluateAsync<string[]>(
            "() => Array.from(document.querySelectorAll(\"ol[aria-label='Photos in post order'] > li\")).map(item => item.id.replace('photo-', ''))");

    // The text a person could read or copy in one page section: visible text, field values and the markup (link targets).
    private static Task<string> SectionTextAsync(IPage page, string headingId) =>
        page.EvaluateAsync<string>(
            "id => { const section = document.getElementById(id).closest('section'); return section.innerText + '\\n' + "
            + "Array.from(section.querySelectorAll('input,textarea')).map(field => field.value).join('\\n') + '\\n' + section.innerHTML; }",
            headingId);

    private static async Task AssertNoHorizontalScrollAsync(IPage page)
    {
        bool fits = await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth");
        Assert.True(fits, "The page scrolls horizontally at a narrow width.");
    }

    private static async Task AssertTouchTargetAsync(ILocator control)
    {
        LocatorBoundingBoxResult box = await control.BoundingBoxAsync() ?? throw new InvalidOperationException("The control is not visible.");
        Assert.True(box.Height >= MinimumTouchTargetPixels, $"The control is {box.Height} px tall; touch targets need {MinimumTouchTargetPixels} px.");
    }

    private async Task AssertDraftAsync(
        Guid draftId,
        string facebookStatus,
        string instagramStatus,
        string facebookCaption,
        string instagramCaption,
        string[] photoIds)
    {
        JsonElement draft = await _fixture.Seed.GetSocialDraftAsync(draftId);
        Assert.Equal(facebookStatus, draft.GetProperty("facebook").GetProperty("status").GetString());
        Assert.Equal(instagramStatus, draft.GetProperty("instagram").GetProperty("status").GetString());
        Assert.Equal(facebookCaption, draft.GetProperty("facebook").GetProperty("caption").GetString());
        Assert.Equal(instagramCaption, draft.GetProperty("instagram").GetProperty("caption").GetString());
        string[] stored = [.. draft.GetProperty("photos").EnumerateArray().Select(photo => photo.GetProperty("id").GetString()!)];
        Assert.Equal(photoIds, stored);
    }

    private async Task<IBrowserContext> NewOwnerContextAsync()
    {
        IBrowserContext context = await _fixture.NewContextAsync(PhoneViewportWidth, PhoneViewportHeight);
        await context.GrantPermissionsAsync(
            ["clipboard-read", "clipboard-write"],
            new BrowserContextGrantPermissionsOptions { Origin = _fixture.BaseUrl });
        return context;
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";
}
