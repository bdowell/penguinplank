using System.Net;
using System.Net.Http.Headers;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Marketing;
using PenguinPlank.Web.Api;

namespace PenguinPlank.UnitTests.Web;

public sealed class SocialDraftApiClientTests
{
    private const string CsrfJson = """{"requestToken":"csrf-1","headerName":"X-CSRF-TOKEN"}""";
    private static readonly Uri s_origin = new("https://app.example/");
    private static readonly Guid s_draftId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_photoId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task ListAsync_StatusAndPaging_SendsQueryAndReadsThePageAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(_ => Json("""{"items":[],"totalCount":0,"pageNumber":2,"pageSize":10}"""));

        ApiResult<PagedResponse<SocialDraftListItemResponse>> result =
            await client.ListAsync("needs-action", new PagingOptions(Page: 2, PageSize: 10));

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value!.PageNumber);
        RecordedRequest request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.EndsWith("/api/v1/social-drafts?status=needs-action&page=2&pageSize=10", request.Uri, StringComparison.Ordinal);
        Assert.DoesNotContain("Idempotency-Key", request.Headers.Keys);
    }

    [Fact]
    public async Task ListAsync_NoFilter_SendsNoQueryAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(_ => Json("""{"items":[],"totalCount":0,"pageNumber":1,"pageSize":25}"""));

        await client.ListAsync(status: null);

        Assert.EndsWith("/api/v1/social-drafts", handler.Requests.Single().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreviewAsync_ProductRestock_SendsTheSourceAsQueryAndStoresNothingAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(_ =>
            Json("""{"facebookCaption":"f","instagramCaption":"i","availability":"Available","warnings":[]}"""));
        var variantId = Guid.Parse("33333333-3333-3333-3333-333333333333");

        ApiResult<SocialDraftPreviewResponse> result = await client.PreviewAsync(new CreateSocialDraftContract
        {
            SourceType = "Product",
            SourceId = s_draftId,
            VariantId = variantId,
            Template = "ProductRestock",
        });

        Assert.Equal("Available", result.Value!.Availability);
        RecordedRequest request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.EndsWith(
            $"/api/v1/social-drafts/preview?sourceType=Product&sourceId={s_draftId:D}&variantId={variantId:D}&template=ProductRestock",
            request.Uri,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateAsync_CallerKey_SendsCsrfAndTheKeyAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(r => Route(r, Json($$"""{"id":"{{s_draftId}}"}""", HttpStatusCode.Created)));

        ApiResult<SocialDraftCreatedResponse> result = await client.CreateAsync(
            new CreateSocialDraftContract { SourceType = "Event", SourceId = s_photoId, Template = "MarketAnnouncement" },
            "retry-key");

        Assert.Equal(s_draftId, result.Value!.Id);
        RecordedRequest post = handler.Requests.Single(r => r.Method == HttpMethod.Post);
        Assert.EndsWith("/api/v1/social-drafts", post.Uri, StringComparison.Ordinal);
        Assert.Equal("retry-key", post.Headers["Idempotency-Key"]);
        Assert.Equal("csrf-1", post.Headers["X-CSRF-TOKEN"]);
        Assert.Contains("\"template\":\"MarketAnnouncement\"", post.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateAsync_NoKey_GeneratesOneAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(r => Route(r, Json($$"""{"id":"{{s_draftId}}"}""")));

        await client.CreateAsync(new CreateSocialDraftContract { SourceType = "Event", SourceId = s_photoId, Template = "MarketAnnouncement" });

        Assert.Equal("key-1", handler.Requests.Single(r => r.Method == HttpMethod.Post).Headers["Idempotency-Key"]);
    }

    [Fact]
    public async Task GetAsync_ReadsTheDraftAndItsETagAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(_ => Json(DraftJson("version-7")));

        ApiResult<SocialDraftResponse> result = await client.GetAsync(s_draftId);

        Assert.Equal("version-7", result.Value!.ETag);
        Assert.Equal(s_photoId, Assert.Single(result.Value.Photos).Id);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}", handler.Requests.Single().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetWarningsAsync_ReadsTheListAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(_ => Json("""[{"code":"EventDateChanged","message":"Changed"}]"""));

        ApiResult<IReadOnlyList<SocialDraftWarningResponse>> result = await client.GetWarningsAsync(s_draftId);

        Assert.Equal("EventDateChanged", Assert.Single(result.Value!).Code);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}/warnings", handler.Requests.Single().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateAsync_SendsPutWithIfMatchAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(r => Route(r, new HttpResponseMessage(HttpStatusCode.NoContent)));

        ApiResult result = await client.UpdateAsync(
            s_draftId,
            new UpdateSocialDraftContract { FacebookCaption = "f", InstagramCaption = "i", TargetDate = new DateOnly(2027, 3, 4) },
            "version-7");

        Assert.True(result.IsSuccess);
        RecordedRequest put = handler.Requests.Single(r => r.Method == HttpMethod.Put);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}", put.Uri, StringComparison.Ordinal);
        Assert.Equal("\"version-7\"", put.Headers["If-Match"]);
        Assert.Equal("csrf-1", put.Headers["X-CSRF-TOKEN"]);
        Assert.Contains("\"targetDate\":\"2027-03-04\"", put.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateAsync_StaleVersion_MapsTo412StaleAsync()
    {
        (SocialDraftApiClient client, _) = Create(r => Route(r, new HttpResponseMessage(HttpStatusCode.PreconditionFailed)));

        ApiResult result = await client.UpdateAsync(
            s_draftId,
            new UpdateSocialDraftContract { FacebookCaption = "f", InstagramCaption = "i" },
            "old");

        Assert.True(result.Error!.IsStaleVersion);
    }

    [Fact]
    public async Task RefreshAsync_SendsPostWithIfMatchAndNoBodyAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(r => Route(r, new HttpResponseMessage(HttpStatusCode.NoContent)));

        await client.RefreshAsync(s_draftId, "version-7");

        RecordedRequest post = handler.Requests.Single(r => r.Method == HttpMethod.Post);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}/refresh", post.Uri, StringComparison.Ordinal);
        Assert.Equal("\"version-7\"", post.Headers["If-Match"]);
        Assert.Equal(string.Empty, post.Body);
    }

    [Fact]
    public async Task SetChannelStatusAsync_SendsStatusAndUrlToTheChannelRouteAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(r => Route(r, new HttpResponseMessage(HttpStatusCode.NoContent)));

        await client.SetChannelStatusAsync(
            s_draftId,
            "facebook",
            new SetSocialChannelStatusContract { Status = "Published", PostUrl = "https://facebook.com/p/1" },
            "version-7");

        RecordedRequest put = handler.Requests.Single(r => r.Method == HttpMethod.Put);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}/channels/facebook/status", put.Uri, StringComparison.Ordinal);
        Assert.Equal("\"version-7\"", put.Headers["If-Match"]);
        Assert.Contains("\"status\":\"Published\"", put.Body, StringComparison.Ordinal);
        Assert.Contains("https://facebook.com/p/1", put.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListLibraryPhotosAsync_ReadsTheEligiblePhotosAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(_ =>
            Json($$"""[{"mediaAssetId":"{{s_photoId}}","caption":"Booth","mimeType":"image/png","sizeBytes":42}]"""));

        ApiResult<IReadOnlyList<SocialLibraryPhotoResponse>> result = await client.ListLibraryPhotosAsync(s_draftId);

        Assert.Equal(42, Assert.Single(result.Value!).SizeBytes);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}/library-photos", handler.Requests.Single().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AddLibraryPhotoAsync_SendsTheAssetIdWithAKeyAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(r => Route(r, Json($$"""{"photoId":"{{s_photoId}}"}""", HttpStatusCode.Created)));

        ApiResult<SocialPhotoAddedResponse> result = await client.AddLibraryPhotoAsync(s_draftId, s_photoId, "add-key");

        Assert.Equal(s_photoId, result.Value!.PhotoId);
        RecordedRequest post = handler.Requests.Single(r => r.Method == HttpMethod.Post);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}/photos/library", post.Uri, StringComparison.Ordinal);
        Assert.Equal("add-key", post.Headers["Idempotency-Key"]);
        Assert.Contains($"\"mediaAssetId\":\"{s_photoId:D}\"", post.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UploadPhotosAsync_SeveralFiles_SendsMultipartPartsWithNamesCsrfAndKeyAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(r => Route(r, Json($$"""{"photoIds":["{{s_photoId}}"]}""", HttpStatusCode.Created)));

        ApiResult<SocialPhotosUploadedResponse> result = await client.UploadPhotosAsync(
            s_draftId,
            [
                new SocialPhotoUpload("booth one.jpg", "image/jpeg", [1, 2, 3]),
                new SocialPhotoUpload("booth-two.png", "image/png", [4, 5, 6]),
            ],
            "upload-key");

        Assert.Equal(s_photoId, Assert.Single(result.Value!.PhotoIds));
        RecordedRequest post = handler.Requests.Single(r => r.Method == HttpMethod.Post);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}/photos", post.Uri, StringComparison.Ordinal);
        Assert.Equal("upload-key", post.Headers["Idempotency-Key"]);
        Assert.Equal("csrf-1", post.Headers["X-CSRF-TOKEN"]);
        Assert.Equal(2, CountOf(post.Body, "name=files"));
        Assert.Contains("filename=\"booth one.jpg\"", post.Body, StringComparison.Ordinal);
        Assert.Contains("filename=booth-two.png", post.Body, StringComparison.Ordinal);
        Assert.Contains("Content-Type: image/jpeg", post.Body, StringComparison.Ordinal);
        Assert.Contains("Content-Type: image/png", post.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UploadPhotosAsync_NoFiles_ThrowsWithoutSendingAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(_ => Json("{}"));

        await Assert.ThrowsAsync<ArgumentException>(() => client.UploadPhotosAsync(s_draftId, []));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ReorderPhotosAsync_SendsThePermutationAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(r => Route(r, new HttpResponseMessage(HttpStatusCode.NoContent)));

        await client.ReorderPhotosAsync(s_draftId, [s_photoId, s_draftId]);

        RecordedRequest put = handler.Requests.Single(r => r.Method == HttpMethod.Put);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}/photos/order", put.Uri, StringComparison.Ordinal);
        Assert.DoesNotContain("If-Match", put.Headers.Keys);
        Assert.Contains($"\"photoIds\":[\"{s_photoId:D}\",\"{s_draftId:D}\"]", put.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RemovePhotoAsync_SendsDeleteWithCsrfAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(r => Route(r, new HttpResponseMessage(HttpStatusCode.NoContent)));

        ApiResult result = await client.RemovePhotoAsync(s_draftId, s_photoId);

        Assert.True(result.IsSuccess);
        RecordedRequest delete = handler.Requests.Single(r => r.Method == HttpMethod.Delete);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}/photos/{s_photoId:D}", delete.Uri, StringComparison.Ordinal);
        Assert.Equal("csrf-1", delete.Headers["X-CSRF-TOKEN"]);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "?download=true")]
    public async Task GetPhotoAsync_ServerFileName_ReturnsBytesAndTheServerNameAsync(bool download, string expectedQuery)
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(_ => Bytes([9, 8, 7], "image/jpeg", "attachment; filename=\"03-booth.jpg\""));

        ApiResult<SocialPhotoDownload> result = await client.GetPhotoAsync(s_draftId, s_photoId, download);

        Assert.True(result.IsSuccess);
        Assert.Equal("03-booth.jpg", result.Value!.FileName);
        Assert.Equal([9, 8, 7], result.Value.Bytes);
        Assert.Equal("image/jpeg", result.Value.ContentType);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}/photos/{s_photoId:D}/content{expectedQuery}", handler.Requests.Single().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetPhotoAsync_EncodedFileName_PrefersTheUtf8NameAsync()
    {
        (SocialDraftApiClient client, _) = Create(_ => Bytes([1], "image/png", "attachment; filename=\"fallback.png\"; filename*=UTF-8''caf%C3%A9.png"));

        ApiResult<SocialPhotoDownload> result = await client.GetPhotoAsync(s_draftId, s_photoId, download: true);

        Assert.Equal("café.png", result.Value!.FileName);
    }

    [Fact]
    public async Task GetPhotoAsync_NoDisposition_FallsBackToThePhotoIdWithAnExtensionAsync()
    {
        (SocialDraftApiClient client, _) = Create(_ => Bytes([1], "image/webp", disposition: null));

        ApiResult<SocialPhotoDownload> result = await client.GetPhotoAsync(s_draftId, s_photoId, download: false);

        Assert.Equal($"{s_photoId:D}.webp", result.Value!.FileName);
    }

    [Fact]
    public async Task GetPhotoAsync_NotFound_ReturnsTheTypedErrorAsync()
    {
        (SocialDraftApiClient client, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        ApiResult<SocialPhotoDownload> result = await client.GetPhotoAsync(s_draftId, s_photoId, download: false);

        Assert.Equal(ApiErrorKind.NotFound, result.Error!.Kind);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task GetPhotosZipAsync_ServerFileName_ReturnsTheZipAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(_ => Bytes([80, 75], "application/zip", "attachment; filename=market-photos.zip"));

        ApiResult<SocialPhotoDownload> result = await client.GetPhotosZipAsync(s_draftId);

        Assert.Equal("market-photos.zip", result.Value!.FileName);
        Assert.Equal([80, 75], result.Value.Bytes);
        Assert.EndsWith($"/api/v1/social-drafts/{s_draftId:D}/photos.zip", handler.Requests.Single().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetPhotosZipAsync_NoDisposition_FallsBackToTheDraftIdZipAsync()
    {
        (SocialDraftApiClient client, _) = Create(_ => Bytes([80, 75], "application/zip", disposition: null));

        ApiResult<SocialPhotoDownload> result = await client.GetPhotosZipAsync(s_draftId);

        Assert.Equal($"{s_draftId:D}.zip", result.Value!.FileName);
    }

    [Fact]
    public async Task RefreshAsync_BlankETag_ThrowsWithoutSendingAsync()
    {
        (SocialDraftApiClient client, FakeHttpMessageHandler handler) = Create(_ => Json("{}"));

        await Assert.ThrowsAsync<ArgumentException>(() => client.RefreshAsync(s_draftId, " "));

        Assert.Empty(handler.Requests);
    }

    private static int CountOf(string text, string value)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private static string DraftJson(string eTag) => $$"""
        {
          "id":"{{s_draftId}}","sourceType":"Event","sourceId":"{{s_draftId}}","sourceLabel":"Fair","sourceExists":true,
          "template":"MarketAnnouncement",
          "facebook":{"caption":"f","status":"Draft"},
          "instagram":{"caption":"i","status":"Draft"},
          "photos":[{"id":"{{s_photoId}}","order":1,"kind":"Upload","mimeType":"image/jpeg"}],
          "warnings":[],
          "eTag":"{{eTag}}"
        }
        """;

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        FakeHttpMessageHandler.Json(status, json);

    private static HttpResponseMessage Bytes(byte[] bytes, string contentType, string? disposition)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        if (disposition is not null)
        {
            response.Content.Headers.ContentDisposition = ContentDispositionHeaderValue.Parse(disposition);
        }

        return response;
    }

    private static HttpResponseMessage Route(RecordedRequest request, HttpResponseMessage mutationResponse) =>
        request.Uri.EndsWith(ApiRequestSender.CsrfPath, StringComparison.Ordinal)
            ? FakeHttpMessageHandler.Json(HttpStatusCode.OK, CsrfJson)
            : mutationResponse;

    private static (SocialDraftApiClient Client, FakeHttpMessageHandler Handler) Create(Func<RecordedRequest, HttpResponseMessage> responder)
    {
        var handler = new FakeHttpMessageHandler(responder);
        var sender = new ApiRequestSender(new HttpClient(handler) { BaseAddress = s_origin }, new SequentialKeys());
        return (new SocialDraftApiClient(sender), handler);
    }

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }
}
