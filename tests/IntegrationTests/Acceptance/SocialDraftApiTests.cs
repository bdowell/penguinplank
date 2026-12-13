using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;
using static IntegrationTests.Acceptance.SocialDraftApiHarness;

namespace IntegrationTests.Acceptance;

/// <summary>
/// The content planner through the real API and SQL Server: create from an event, captions that stay put, per-channel
/// status and post URL rules, the photo set (upload, library, order, remove), photo response headers and the zip.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed partial class SocialDraftApiTests(AcceptanceApiFactory factory)
{
    private readonly SocialDraftApiHarness _harness = new(factory);

    [GeneratedRegex(@"^0\d-[a-z0-9-]+\.png$")]
    private static partial Regex OrderedPngName();

    [Fact]
    public async Task Create_FromAnEvent_FillsSeparateCaptionsAStartingStatusAndTheTargetDateAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();

        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);

        (JsonElement draft, string eTag) = await GetDraftAsync(owner, draftId);
        string facebook = draft.GetProperty("facebook").GetProperty("caption").GetString()!;
        string instagram = draft.GetProperty("instagram").GetProperty("caption").GetString()!;
        Assert.Contains(marketEvent.Name, facebook, StringComparison.Ordinal);
        Assert.Contains(marketEvent.Name, instagram, StringComparison.Ordinal);
        Assert.DoesNotContain('#', facebook);
        Assert.Contains("#handmade", instagram, StringComparison.Ordinal);
        Assert.Equal("Draft", draft.GetProperty("facebook").GetProperty("status").GetString());
        Assert.Equal("Draft", draft.GetProperty("instagram").GetProperty("status").GetString());
        Assert.Equal("2026-12-12", draft.GetProperty("targetDate").GetString());
        Assert.Equal("Event", draft.GetProperty("sourceType").GetString());
        Assert.Equal(marketEvent.Name, draft.GetProperty("sourceLabel").GetString());
        Assert.Empty(draft.GetProperty("photos").EnumerateArray());
        Assert.Empty(draft.GetProperty("warnings").EnumerateArray());
        Assert.True(draft.GetProperty("sourceExists").GetBoolean());
        Assert.False(string.IsNullOrEmpty(eTag));
    }

    [Fact]
    public async Task Create_SameIdempotencyKeyTwice_ReturnsTheSameDraftAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        string key = Guid.NewGuid().ToString();
        object body = new { sourceType = "Event", sourceId = marketEvent.Id, template = "MarketAnnouncement" };

        using HttpResponseMessage first = await SendJsonAsync(owner, HttpMethod.Post, Route, body, idempotencyKey: key);
        using HttpResponseMessage second = await SendJsonAsync(owner, HttpMethod.Post, Route, body, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(
            (await ReadJsonAsync(first)).GetProperty("id").GetGuid(),
            (await ReadJsonAsync(second)).GetProperty("id").GetGuid());
        await using PenguinPlankDbContext verify = factory.CreateContext();
        Assert.Equal(1, await verify.SocialDrafts.CountAsync(draft => draft.SourceId == marketEvent.Id));
    }

    [Fact]
    public async Task Create_InvalidRequests_AreRejectedWithTheRightStatusAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        string key = Guid.NewGuid().ToString();

        using HttpResponseMessage missingSource = await SendJsonAsync(
            owner, HttpMethod.Post, Route, new { sourceType = "Event", sourceId = Guid.NewGuid(), template = "MarketAnnouncement" }, idempotencyKey: key);
        using HttpResponseMessage wrongTemplate = await SendJsonAsync(
            owner, HttpMethod.Post, Route, new { sourceType = "Event", sourceId = marketEvent.Id, template = "ProductRestock" }, idempotencyKey: Guid.NewGuid().ToString());
        using HttpResponseMessage numericType = await SendJsonAsync(
            owner, HttpMethod.Post, Route, new { sourceType = "1", sourceId = marketEvent.Id, template = "MarketAnnouncement" }, idempotencyKey: Guid.NewGuid().ToString());
        using HttpResponseMessage noKey = await SendJsonAsync(
            owner, HttpMethod.Post, Route, new { sourceType = "Event", sourceId = marketEvent.Id, template = "MarketAnnouncement" });

        Assert.Equal(HttpStatusCode.NotFound, missingSource.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongTemplate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, numericType.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        await using PenguinPlankDbContext verify = factory.CreateContext();
        Assert.False(await verify.SocialDrafts.AnyAsync(draft => draft.SourceId == marketEvent.Id));
    }

    [Fact]
    public async Task Update_SavesCaptionsAndTargetDateAndRejectsAStaleOrMissingVersionAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        (_, string eTag) = await GetDraftAsync(owner, draftId);
        object edit = new { facebookCaption = "My own Facebook words", instagramCaption = "My own Instagram words", targetDate = "2026-12-10" };

        using HttpResponseMessage saved = await SendJsonAsync(owner, HttpMethod.Put, $"{Route}/{draftId}", edit, ifMatch: eTag);
        using HttpResponseMessage stale = await SendJsonAsync(owner, HttpMethod.Put, $"{Route}/{draftId}", edit, ifMatch: eTag);
        using HttpResponseMessage noHeader = await SendJsonAsync(owner, HttpMethod.Put, $"{Route}/{draftId}", edit);

        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        Assert.False(string.IsNullOrEmpty(saved.Headers.ETag?.Tag));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noHeader.StatusCode);
        (JsonElement draft, string newTag) = await GetDraftAsync(owner, draftId);
        Assert.Equal(saved.Headers.ETag!.Tag, newTag);
        Assert.Equal("My own Facebook words", draft.GetProperty("facebook").GetProperty("caption").GetString());
        Assert.Equal("My own Instagram words", draft.GetProperty("instagram").GetProperty("caption").GetString());
        Assert.Equal("2026-12-10", draft.GetProperty("targetDate").GetString());
    }

    [Fact]
    public async Task Refresh_ReplacesEditedCaptionsFromTheCurrentDetailsAndAnEventChangeOnlyWarnsAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        (JsonElement created, string eTag) = await GetDraftAsync(owner, draftId);
        string original = created.GetProperty("facebook").GetProperty("caption").GetString()!;
        using (HttpResponseMessage edited = await SendJsonAsync(
            owner, HttpMethod.Put, $"{Route}/{draftId}", new { facebookCaption = "Edited by hand", instagramCaption = "Edited too", targetDate = (string?)null }, ifMatch: eTag))
        {
            Assert.Equal(HttpStatusCode.NoContent, edited.StatusCode);
        }

        string renamed = $"Renamed {marketEvent.Name}";
        await using (PenguinPlankDbContext context = factory.CreateContext())
        {
            await context.Events.Where(item => item.Id == marketEvent.Id).ExecuteUpdateAsync(set => set.SetProperty(item => item.Name, renamed));
        }

        // Opening and re-checking warn, and never touch a caption.
        (JsonElement opened, string openedTag) = await GetDraftAsync(owner, draftId);
        Assert.Equal("Edited by hand", opened.GetProperty("facebook").GetProperty("caption").GetString());
        string[] codes = [.. opened.GetProperty("warnings").EnumerateArray().Select(warning => warning.GetProperty("code").GetString()!)];
        Assert.Contains("EventNameChanged", codes);
        using (HttpResponseMessage warnings = await owner.GetAsync($"{Route}/{draftId}/warnings"))
        {
            JsonElement array = await ReadJsonAsync(warnings);
            Assert.Equal(JsonValueKind.Array, array.ValueKind);
            Assert.Contains(array.EnumerateArray(), warning => warning.GetProperty("code").GetString() == "EventNameChanged");
        }

        Assert.Equal(openedTag, (await GetDraftAsync(owner, draftId)).ETag);

        using HttpResponseMessage refreshed = await SendJsonAsync(owner, HttpMethod.Post, $"{Route}/{draftId}/refresh", null, ifMatch: openedTag);
        Assert.Equal(HttpStatusCode.NoContent, refreshed.StatusCode);
        (JsonElement after, _) = await GetDraftAsync(owner, draftId);
        string facebook = after.GetProperty("facebook").GetProperty("caption").GetString()!;
        Assert.Contains(renamed, facebook, StringComparison.Ordinal);
        Assert.NotEqual(original, facebook);
        Assert.Empty(after.GetProperty("warnings").EnumerateArray());
    }

    [Fact]
    public async Task ChannelStatus_ChangesOneChannelOnlyAndCopyAndDownloadLeaveEverythingAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        Guid photoId = (await UploadAsync(owner, draftId, (Png(3), "a.png", "image/png")))[0];
        (JsonElement before, string eTag) = await GetDraftAsync(owner, draftId);

        using HttpResponseMessage scheduled = await SendJsonAsync(
            owner, HttpMethod.Put, $"{Route}/{draftId}/channels/Facebook/status",
            new { status = "Scheduled", postUrl = "https://www.facebook.com/penguinplank/posts/123" }, ifMatch: eTag);

        Assert.Equal(HttpStatusCode.NoContent, scheduled.StatusCode);
        (JsonElement after, string afterTag) = await GetDraftAsync(owner, draftId);
        JsonElement facebook = after.GetProperty("facebook");
        Assert.Equal("Scheduled", facebook.GetProperty("status").GetString());
        Assert.Equal("https://www.facebook.com/penguinplank/posts/123", facebook.GetProperty("postUrl").GetString());
        Assert.NotEqual(JsonValueKind.Null, facebook.GetProperty("statusChangedAtUtc").ValueKind);
        Assert.Equal("Draft", after.GetProperty("instagram").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, after.GetProperty("instagram").GetProperty("statusChangedAtUtc").ValueKind);
        Assert.Equal(before.GetProperty("facebook").GetProperty("caption").GetString(), facebook.GetProperty("caption").GetString());
        Assert.Equal(before.GetProperty("instagram").GetProperty("caption").GetString(), after.GetProperty("instagram").GetProperty("caption").GetString());
        Assert.Equal(PhotoIds(before), PhotoIds(after));

        // Copying and downloading are reads: the warnings re-check, the photo and the zip change no status or version.
        using (await owner.GetAsync($"{Route}/{draftId}/warnings"))
        using (await owner.GetAsync($"{Route}/{draftId}/photos/{photoId}/content?download=true"))
        using (await owner.GetAsync($"{Route}/{draftId}/photos.zip"))
        {
        }

        (JsonElement final, string finalTag) = await GetDraftAsync(owner, draftId);
        Assert.Equal(afterTag, finalTag);
        Assert.Equal("Scheduled", final.GetProperty("facebook").GetProperty("status").GetString());
        Assert.Equal("Draft", final.GetProperty("instagram").GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("http://www.facebook.com/penguinplank/posts/1")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/relative/path")]
    [InlineData("ftp://example.com/post")]
    [InlineData("not a url")]
    public async Task ChannelStatus_PostUrlThatIsNotAbsoluteHttps_IsRejectedAndNothingChangesAsync(string postUrl)
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        (_, string eTag) = await GetDraftAsync(owner, draftId);

        using HttpResponseMessage response = await SendJsonAsync(
            owner, HttpMethod.Put, $"{Route}/{draftId}/channels/instagram/status", new { status = "Published", postUrl }, ifMatch: eTag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        (JsonElement draft, string tag) = await GetDraftAsync(owner, draftId);
        Assert.Equal(eTag, tag);
        Assert.Equal("Draft", draft.GetProperty("instagram").GetProperty("status").GetString());
    }

    [Fact]
    public async Task ChannelStatus_OtherRules_UrlLengthDraftClearsUrlUnknownChannelAndStatusAndVersionAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        (_, string eTag) = await GetDraftAsync(owner, draftId);
        string tooLong = "https://example.com/" + new string('a', 2049 - "https://example.com/".Length);
        string atLimit = "https://example.com/" + new string('a', 2048 - "https://example.com/".Length);
        string uri = $"{Route}/{draftId}/channels/facebook/status";

        using HttpResponseMessage longUrl = await SendJsonAsync(owner, HttpMethod.Put, uri, new { status = "Published", postUrl = tooLong }, ifMatch: eTag);
        using HttpResponseMessage badStatus = await SendJsonAsync(owner, HttpMethod.Put, uri, new { status = "Posted" }, ifMatch: eTag);
        using HttpResponseMessage numericStatus = await SendJsonAsync(owner, HttpMethod.Put, uri, new { status = "1" }, ifMatch: eTag);
        using HttpResponseMessage badChannel = await SendJsonAsync(
            owner, HttpMethod.Put, $"{Route}/{draftId}/channels/twitter/status", new { status = "Scheduled" }, ifMatch: eTag);
        using HttpResponseMessage noHeader = await SendJsonAsync(owner, HttpMethod.Put, uri, new { status = "Scheduled" });
        using HttpResponseMessage atLimitResponse = await SendJsonAsync(owner, HttpMethod.Put, uri, new { status = "Published", postUrl = atLimit }, ifMatch: eTag);
        string newTag = atLimitResponse.Headers.ETag!.Tag;
        using HttpResponseMessage stale = await SendJsonAsync(owner, HttpMethod.Put, uri, new { status = "Scheduled" }, ifMatch: eTag);
        using HttpResponseMessage backToDraft = await SendJsonAsync(
            owner, HttpMethod.Put, uri, new { status = "Draft", postUrl = "https://example.com/ignored" }, ifMatch: newTag);

        Assert.Equal(HttpStatusCode.BadRequest, longUrl.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, numericStatus.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, badChannel.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noHeader.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, atLimitResponse.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, backToDraft.StatusCode);
        (JsonElement draft, _) = await GetDraftAsync(owner, draftId);
        Assert.Equal("Draft", draft.GetProperty("facebook").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("facebook").GetProperty("postUrl").ValueKind);
    }

    [Fact]
    public async Task Photos_UploadLibraryReorderAndRemove_KeepOrderAndNeverTouchTheDraftVersionAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        byte[] libraryBytes = Png(9);
        Guid libraryAssetId = await _harness.SeedLibraryPhotoAsync(marketEvent.Id, libraryBytes);
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        (_, string versionAtStart) = await GetDraftAsync(owner, draftId);

        using HttpResponseMessage listed = await owner.GetAsync($"{Route}/{draftId}/library-photos");
        JsonElement library = await ReadJsonAsync(listed);
        Assert.Equal(JsonValueKind.Array, library.ValueKind);
        Assert.Equal(libraryAssetId, Assert.Single(library.EnumerateArray()).GetProperty("mediaAssetId").GetGuid());

        using HttpResponseMessage addedLibrary = await SendJsonAsync(
            owner, HttpMethod.Post, $"{Route}/{draftId}/photos/library", new { mediaAssetId = libraryAssetId });
        Assert.Equal(HttpStatusCode.OK, addedLibrary.StatusCode);
        Guid libraryPhotoId = (await ReadJsonAsync(addedLibrary)).GetProperty("photoId").GetGuid();
        Guid[] uploaded = await UploadAsync(owner, draftId, (Png(1), "client name one.png", "image/png"), (Png(2), "client name two.png", "image/png"));

        (JsonElement draft, string versionAfterAdds) = await GetDraftAsync(owner, draftId);
        Assert.Equal([libraryPhotoId, uploaded[0], uploaded[1]], PhotoIds(draft));
        Assert.Equal(["Library", "Upload", "Upload"], [.. draft.GetProperty("photos").EnumerateArray().Select(photo => photo.GetProperty("kind").GetString()!)]);
        Assert.Equal([1, 2, 3], [.. draft.GetProperty("photos").EnumerateArray().Select(photo => photo.GetProperty("order").GetInt32())]);
        Assert.Equal(versionAtStart, versionAfterAdds);

        Guid[] reversed = [uploaded[1], uploaded[0], libraryPhotoId];
        using HttpResponseMessage reordered = await SendJsonAsync(owner, HttpMethod.Put, $"{Route}/{draftId}/photos/order", new { photoIds = reversed });
        Assert.Equal(HttpStatusCode.NoContent, reordered.StatusCode);
        Assert.Equal(reversed, PhotoIds((await GetDraftAsync(owner, draftId)).Draft));

        using HttpResponseMessage removed = await SendJsonAsync(owner, HttpMethod.Delete, $"{Route}/{draftId}/photos/{uploaded[0]}", null);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        (JsonElement afterRemove, string versionAtEnd) = await GetDraftAsync(owner, draftId);
        Assert.Equal([uploaded[1], libraryPhotoId], PhotoIds(afterRemove));
        Assert.Equal([1, 2], [.. afterRemove.GetProperty("photos").EnumerateArray().Select(photo => photo.GetProperty("order").GetInt32())]);
        Assert.Equal(versionAtStart, versionAtEnd);

        // Removing a photo from a draft never deletes the library asset or its file.
        await using PenguinPlankDbContext verify = factory.CreateContext();
        Assert.True(await verify.MediaAssets.AnyAsync(asset => asset.Id == libraryAssetId));
        using HttpResponseMessage libraryBytesResponse = await owner.GetAsync($"{Route}/{draftId}/photos/{libraryPhotoId}/content");
        Assert.Equal(libraryBytes, await libraryBytesResponse.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task ReorderPhotos_NotAPermutation_Returns400WithTheReloadMessageAndChangesNothingAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        Guid[] photos = await UploadAsync(owner, draftId, (Png(1), "a.png", "image/png"), (Png(2), "b.png", "image/png"));
        string uri = $"{Route}/{draftId}/photos/order";

        using HttpResponseMessage missing = await SendJsonAsync(owner, HttpMethod.Put, uri, new { photoIds = new[] { photos[0] } });
        using HttpResponseMessage duplicate = await SendJsonAsync(owner, HttpMethod.Put, uri, new { photoIds = new[] { photos[0], photos[0] } });
        using HttpResponseMessage foreign = await SendJsonAsync(owner, HttpMethod.Put, uri, new { photoIds = new[] { photos[0], Guid.NewGuid() } });

        foreach (HttpResponseMessage response in new[] { missing, duplicate, foreign })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("The photos changed. Reload the draft.", await DetailAsync(response));
        }

        Assert.Equal(photos, PhotoIds((await GetDraftAsync(owner, draftId)).Draft));
    }

    [Fact]
    public async Task Upload_RulesFieldNameTypeLimitAndReplay_AreEnforcedAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        string uri = $"{Route}/{draftId}/photos";

        using MultipartFormDataContent wrongField = Form("file", (Png(1), "a.png", "image/png"));
        using HttpResponseMessage wrongFieldResponse = await SendAsync(owner, HttpMethod.Post, uri, wrongField, idempotencyKey: Guid.NewGuid().ToString());
        using MultipartFormDataContent notAnImage = Form(("just text, not an image"u8.ToArray(), "notes.png", "image/png"));
        using HttpResponseMessage notAnImageResponse = await SendAsync(owner, HttpMethod.Post, uri, notAnImage, idempotencyKey: Guid.NewGuid().ToString());
        using MultipartFormDataContent gif = Form(([.. "GIF89a"u8, 1, 0, 1, 0, 0, 0, 0, 0, 0, 0], "a.gif", "image/gif"));
        using HttpResponseMessage gifResponse = await SendAsync(owner, HttpMethod.Post, uri, gif, idempotencyKey: Guid.NewGuid().ToString());
        using MultipartFormDataContent noKeyForm = Form((Png(1), "a.png", "image/png"));
        using HttpResponseMessage noKey = await SendAsync(owner, HttpMethod.Post, uri, noKeyForm);
        using HttpResponseMessage notMultipart = await SendJsonAsync(owner, HttpMethod.Post, uri, new { files = 1 }, idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.BadRequest, wrongFieldResponse.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, notAnImageResponse.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, gifResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, notMultipart.StatusCode);
        Assert.Empty((await GetDraftAsync(owner, draftId)).Draft.GetProperty("photos").EnumerateArray());

        // The same key replays the files already added instead of adding them again.
        string key = Guid.NewGuid().ToString();
        Guid[] first = await UploadWithKeyAsync(owner, uri, key);
        Guid[] replay = await UploadWithKeyAsync(owner, uri, key);
        Assert.Equal(first, replay);
        Assert.Equal(2, PhotoIds((await GetDraftAsync(owner, draftId)).Draft).Length);

        // A draft holds at most ten photos.
        (byte[], string, string)[] eight = [.. Enumerable.Range(0, 8).Select(index => (Png((byte)(10 + index)), $"p{index}.png", "image/png"))];
        Assert.Equal(8, (await UploadAsync(owner, draftId, eight)).Length);
        using MultipartFormDataContent oneMore = Form((Png(99), "extra.png", "image/png"));
        using HttpResponseMessage overLimit = await SendAsync(owner, HttpMethod.Post, uri, oneMore, idempotencyKey: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, overLimit.StatusCode);
        Assert.Contains("at most 10 photos", await DetailAsync(overLimit), StringComparison.Ordinal);
        Assert.Equal(10, PhotoIds((await GetDraftAsync(owner, draftId)).Draft).Length);
    }

    [Fact]
    public async Task PhotoResponses_ArePrivateOrderedAndNotSniffableAndTheZipIsStoredInOrderAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync($"Cherry Market {Guid.NewGuid():N}");
        byte[] first = Png(11);
        byte[] second = Png(22, 900);
        byte[] third = Png(33, 700);
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        Guid[] photos = await UploadAsync(
            owner,
            draftId,
            (first, "IMG_0001 secret client name.png", "image/png"),
            (second, "IMG_0002.png", "image/png"),
            (third, "IMG_0003.png", "image/png"));
        using HttpResponseMessage reordered = await SendJsonAsync(
            owner, HttpMethod.Put, $"{Route}/{draftId}/photos/order", new { photoIds = new[] { photos[2], photos[0], photos[1] } });
        Assert.Equal(HttpStatusCode.NoContent, reordered.StatusCode);

        using HttpResponseMessage inline = await owner.GetAsync($"{Route}/{draftId}/photos/{photos[0]}/content");
        using HttpResponseMessage download = await owner.GetAsync($"{Route}/{draftId}/photos/{photos[0]}/content?download=true");
        using HttpResponseMessage zip = await owner.GetAsync($"{Route}/{draftId}/photos.zip");

        foreach (HttpResponseMessage response in new[] { inline, download, zip })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl is { NoStore: true, Private: true }, "Photo responses are private and not stored.");
            Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"));
            Assert.DoesNotContain("secret", response.Content.Headers.ContentDisposition?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal("image/png", inline.Content.Headers.ContentType?.MediaType);
        Assert.Equal("inline", inline.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Matches(OrderedPngName(), download.Content.Headers.ContentDisposition!.FileName!);
        Assert.StartsWith("02-cherry-market", download.Content.Headers.ContentDisposition.FileName, StringComparison.Ordinal);
        Assert.Equal(first, await download.Content.ReadAsByteArrayAsync());

        Assert.Equal("application/zip", zip.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", zip.Content.Headers.ContentDisposition?.DispositionType);
        using var archive = new ZipArchive(new MemoryStream(await zip.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
        string[] names = [.. archive.Entries.Select(entry => entry.FullName)];
        Assert.Equal(3, names.Length);
        Assert.Equal(["01-", "02-", "03-"], [.. names.Select(name => name[..3])]);
        Assert.All(names, name => Assert.Matches(OrderedPngName(), name));
        Assert.All(names, name => Assert.DoesNotContain("IMG", name, StringComparison.OrdinalIgnoreCase));
        Assert.All(archive.Entries, entry => Assert.Equal(entry.Length, entry.CompressedLength));
        Assert.Equal([third, first, second], [.. archive.Entries.Select(Read)]);

        // A draft with no photos has nothing to zip.
        Guid empty = await CreateEventDraftAsync(owner, marketEvent.Id);
        using HttpResponseMessage emptyZip = await owner.GetAsync($"{Route}/{empty}/photos.zip");
        Assert.Equal(HttpStatusCode.BadRequest, emptyZip.StatusCode);
    }

    [Fact]
    public async Task UnknownDraftOrPhoto_Is404Async()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);

        using HttpResponseMessage draft = await owner.GetAsync($"{Route}/{Guid.NewGuid()}");
        using HttpResponseMessage photo = await owner.GetAsync($"{Route}/{draftId}/photos/{Guid.NewGuid()}/content");
        using HttpResponseMessage removePhoto = await SendJsonAsync(owner, HttpMethod.Delete, $"{Route}/{draftId}/photos/{Guid.NewGuid()}", null);

        Assert.Equal(HttpStatusCode.NotFound, draft.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, photo.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, removePhoto.StatusCode);
    }

    [Fact]
    public async Task List_FiltersByStatusAndRejectsAnUnknownFilterAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        Event marketEvent = await _harness.SeedEventAsync();
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        foreach (string channel in new[] { "facebook", "instagram" })
        {
            (_, string tag) = await GetDraftAsync(owner, draftId);
            using HttpResponseMessage done = await SendJsonAsync(
                owner, HttpMethod.Put, $"{Route}/{draftId}/channels/{channel}/status", new { status = "Published" }, ifMatch: tag);
            Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);
        }

        Assert.Contains(await ListIdsAsync(owner, "done"), id => id == draftId);
        Assert.DoesNotContain(await ListIdsAsync(owner, "needs-action"), id => id == draftId);
        Assert.Contains(await ListIdsAsync(owner, "all"), id => id == draftId);
        using HttpResponseMessage unknown = await owner.GetAsync($"{Route}?status=bogus");
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    private static async Task<Guid[]> ListIdsAsync(HttpClient owner, string status)
    {
        using HttpResponseMessage response = await owner.GetAsync($"{Route}?status={status}&pageSize=200");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return [.. (await ReadJsonAsync(response)).GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];
    }

    private static async Task<Guid[]> UploadWithKeyAsync(HttpClient owner, string uri, string key)
    {
        using MultipartFormDataContent form = Form((Png(1), "a.png", "image/png"), (Png(2), "b.png", "image/png"));
        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, uri, form, idempotencyKey: key);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return [.. (await ReadJsonAsync(response)).GetProperty("photoIds").EnumerateArray().Select(id => id.GetGuid())];
    }

    private static byte[] Read(ZipArchiveEntry entry)
    {
        using Stream stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
