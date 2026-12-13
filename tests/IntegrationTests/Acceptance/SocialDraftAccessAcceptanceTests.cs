using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Infrastructure.Persistence;
using static IntegrationTests.Acceptance.SocialDraftApiHarness;

namespace IntegrationTests.Acceptance;

/// <summary>
/// The content planner is Owner-only on every route, including photo content, download and the zip: anonymous callers get
/// 401, Staff get 403, the Owner succeeds. Staff cannot reach a draft photo through the media library either.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class SocialDraftAccessAcceptanceTests(AcceptanceApiFactory factory)
{
    private const string StaleIfMatch = "\"AAAAAAAAAAA=\"";
    private readonly SocialDraftApiHarness _harness = new(factory);

    [Fact]
    public async Task EveryRoute_AnonymousIs401StaffIs403AndOwnerSucceedsAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        using HttpClient staff = await _harness.StaffAsync();
        using HttpClient anonymous = factory.CreateApiClient();
        var marketEvent = await _harness.SeedEventAsync();
        Guid libraryAssetId = await _harness.SeedLibraryPhotoAsync(marketEvent.Id, Png(7));
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        Guid photoId = (await UploadAsync(owner, draftId, (Png(1), "one.png", "image/png")))[0];
        var context = new CaseContext(marketEvent.Id, draftId, photoId, libraryAssetId, owner);
        (JsonElement before, string etagBefore) = await GetDraftAsync(owner, draftId);
        long draftsBefore = await CountDraftsAsync(owner);

        foreach (RouteCase route in Cases())
        {
            using HttpResponseMessage anonymousResponse = await SendCaseAsync(anonymous, route, context, ifMatch: StaleIfMatch);
            Assert.True(anonymousResponse.StatusCode == HttpStatusCode.Unauthorized, $"{route.Name}: anonymous got {(int)anonymousResponse.StatusCode}");
            using HttpResponseMessage staffResponse = await SendCaseAsync(staff, route, context, ifMatch: StaleIfMatch);
            Assert.True(staffResponse.StatusCode == HttpStatusCode.Forbidden, $"{route.Name}: staff got {(int)staffResponse.StatusCode}");
        }

        // Refused requests change nothing.
        (JsonElement untouched, string etagAfter) = await GetDraftAsync(owner, draftId);
        Assert.Equal(etagBefore, etagAfter);
        Assert.Equal(PhotoIds(before), PhotoIds(untouched));
        Assert.Equal(draftsBefore, await CountDraftsAsync(owner));

        foreach (RouteCase route in Cases())
        {
            string? ifMatch = route.NeedsIfMatch ? (await GetDraftAsync(owner, draftId)).ETag : null;
            using HttpResponseMessage ownerResponse = await SendCaseAsync(owner, route, context, ifMatch);
            Assert.True(
                ownerResponse.StatusCode == route.OwnerStatus,
                $"{route.Name}: owner got {(int)ownerResponse.StatusCode}: {await ownerResponse.Content.ReadAsStringAsync()}");
        }
    }

    [Fact]
    public async Task MappedSocialDraftRoutes_AllRequireTheOwnerPolicyAsync()
    {
        List<Microsoft.AspNetCore.Routing.RouteEndpoint> routes =
        [
            .. factory.Services.GetServices<Microsoft.AspNetCore.Routing.EndpointDataSource>()
                .SelectMany(source => source.Endpoints)
                .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
                .Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith(Route, StringComparison.Ordinal)),
        ];

        // Photo content and photo download are one route, so the 16 cases cover 15 mapped routes.
        Assert.Equal(15, routes.Count);
        foreach (Microsoft.AspNetCore.Routing.RouteEndpoint endpoint in routes)
        {
            Assert.Contains(
                endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(),
                data => data.Policy == AuthorizationPolicyNames.OwnerOnly);
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
        }
    }

    [Fact]
    public async Task MediaLibraryRoutes_StaffCannotFetchAnUploadedDraftPhotoByIdOrKeyAsync()
    {
        using HttpClient owner = await _harness.OwnerAsync();
        using HttpClient staff = await _harness.StaffAsync();
        var marketEvent = await _harness.SeedEventAsync();
        Guid draftId = await CreateEventDraftAsync(owner, marketEvent.Id);
        Guid photoId = (await UploadAsync(owner, draftId, (Png(5), "private.png", "image/png")))[0];
        string storageKey;
        await using (PenguinPlankDbContext context = factory.CreateContext())
        {
            storageKey = await context.SocialDraftPhotos
                .Where(photo => photo.Id == photoId)
                .Select(photo => photo.StorageKey!)
                .SingleAsync();
        }

        Assert.True(Guid.TryParseExact(storageKey, "N", out Guid keyAsId), "The private storage key is a 32-digit token.");
        foreach (HttpClient client in new[] { staff, owner })
        {
            foreach (Guid id in new[] { photoId, keyAsId })
            {
                using HttpResponseMessage content = await client.GetAsync($"/api/v1/media/{id}/content");
                Assert.Equal(HttpStatusCode.NotFound, content.StatusCode);
                using HttpResponseMessage metadata = await client.GetAsync($"/api/v1/media/{id}");
                Assert.Equal(HttpStatusCode.NotFound, metadata.StatusCode);
            }
        }

        // The photo stays reachable only through the Owner-only draft route.
        using HttpResponseMessage viaDraft = await staff.GetAsync($"{Route}/{draftId}/photos/{photoId}/content");
        Assert.Equal(HttpStatusCode.Forbidden, viaDraft.StatusCode);
        await using PenguinPlankDbContext verify = factory.CreateContext();
        Assert.False(await verify.MediaAssets.AnyAsync(asset => asset.StorageKey == storageKey));
    }

    private static async Task<long> CountDraftsAsync(HttpClient owner)
    {
        using HttpResponseMessage response = await owner.GetAsync(Route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("totalCount").GetInt64();
    }

    private static async Task<HttpResponseMessage> SendCaseAsync(HttpClient client, RouteCase route, CaseContext context, string? ifMatch)
    {
        HttpContent? content = route.Content is null ? null : await route.Content(context);
        using (content)
        {
            return await SendAsync(
                client,
                route.Method,
                route.Uri(context),
                content,
                route.NeedsIfMatch ? ifMatch : null,
                route.NeedsKey ? Guid.NewGuid().ToString() : null);
        }
    }

    // Order matters for the Owner pass: the photo routes run before the photo is removed.
    private static List<RouteCase> Cases() =>
    [
        new("list", HttpMethod.Get, c => Route, null, HttpStatusCode.OK),
        new("preview", HttpMethod.Get, c => $"{Route}/preview?sourceType=Event&sourceId={c.EventId}&template=MarketAnnouncement", null, HttpStatusCode.OK),
        new("create", HttpMethod.Post, c => Route, c => Json(new { sourceType = "Event", sourceId = c.EventId, template = "MarketAnnouncement" }), HttpStatusCode.Created, needsKey: true),
        new("get", HttpMethod.Get, c => $"{Route}/{c.DraftId}", null, HttpStatusCode.OK),
        new("warnings", HttpMethod.Get, c => $"{Route}/{c.DraftId}/warnings", null, HttpStatusCode.OK),
        new("update", HttpMethod.Put, c => $"{Route}/{c.DraftId}", c => Json(new { facebookCaption = "FB", instagramCaption = "IG", targetDate = (string?)null }), HttpStatusCode.NoContent, needsIfMatch: true),
        new("refresh", HttpMethod.Post, c => $"{Route}/{c.DraftId}/refresh", null, HttpStatusCode.NoContent, needsIfMatch: true),
        new("status", HttpMethod.Put, c => $"{Route}/{c.DraftId}/channels/facebook/status", c => Json(new { status = "Scheduled" }), HttpStatusCode.NoContent, needsIfMatch: true),
        new("library photos", HttpMethod.Get, c => $"{Route}/{c.DraftId}/library-photos", null, HttpStatusCode.OK),
        new("add library photo", HttpMethod.Post, c => $"{Route}/{c.DraftId}/photos/library", c => Json(new { mediaAssetId = c.MediaAssetId }), HttpStatusCode.OK),
        new("upload", HttpMethod.Post, c => $"{Route}/{c.DraftId}/photos", c => Task.FromResult<HttpContent?>(Form((Png(2), "two.png", "image/png"))), HttpStatusCode.OK, needsKey: true),
        new("reorder", HttpMethod.Put, c => $"{Route}/{c.DraftId}/photos/order", ReversedOrderAsync, HttpStatusCode.NoContent),
        new("photo content", HttpMethod.Get, c => $"{Route}/{c.DraftId}/photos/{c.PhotoId}/content", null, HttpStatusCode.OK),
        new("photo download", HttpMethod.Get, c => $"{Route}/{c.DraftId}/photos/{c.PhotoId}/content?download=true", null, HttpStatusCode.OK),
        new("zip", HttpMethod.Get, c => $"{Route}/{c.DraftId}/photos.zip", null, HttpStatusCode.OK),
        new("remove photo", HttpMethod.Delete, c => $"{Route}/{c.DraftId}/photos/{c.PhotoId}", null, HttpStatusCode.NoContent),
    ];

    private static Task<HttpContent?> Json(object body) => Task.FromResult<HttpContent?>(System.Net.Http.Json.JsonContent.Create(body));

    private static async Task<HttpContent?> ReversedOrderAsync(CaseContext context)
    {
        (JsonElement draft, _) = await GetDraftAsync(context.Owner, context.DraftId);
        return System.Net.Http.Json.JsonContent.Create(new { photoIds = PhotoIds(draft).Reverse().ToArray() });
    }

    private sealed record CaseContext(Guid EventId, Guid DraftId, Guid PhotoId, Guid MediaAssetId, HttpClient Owner);

    private sealed record RouteCase
    {
        public RouteCase(
            string name,
            HttpMethod method,
            Func<CaseContext, string> uri,
            Func<CaseContext, Task<HttpContent?>>? content,
            HttpStatusCode ownerStatus,
            bool needsIfMatch = false,
            bool needsKey = false)
        {
            Name = name;
            Method = method;
            Uri = uri;
            Content = content;
            OwnerStatus = ownerStatus;
            NeedsIfMatch = needsIfMatch;
            NeedsKey = needsKey;
        }

        public string Name { get; }

        public HttpMethod Method { get; }

        public Func<CaseContext, string> Uri { get; }

        public Func<CaseContext, Task<HttpContent?>>? Content { get; }

        public HttpStatusCode OwnerStatus { get; }

        public bool NeedsIfMatch { get; }

        public bool NeedsKey { get; }
    }
}
