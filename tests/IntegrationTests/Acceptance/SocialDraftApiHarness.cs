using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using IntegrationTests.Marketing;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Media;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Shared arrange and request helpers for the social content planner acceptance tests. Requests go through the real
/// pipeline with the CSRF token, Idempotency-Key and If-Match headers the web client sends.
/// </summary>
internal sealed class SocialDraftApiHarness(AcceptanceApiFactory factory)
{
    public const string Route = "/api/v1/social-drafts";
    public const string StaffPassword = "Staff!Member#2025";

    private static readonly byte[] s_pngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

    public AcceptanceApiFactory Factory { get; } = factory;

    /// <summary>A PNG-signature file whose body is filled with <paramref name="fill"/>, so photos can be told apart.</summary>
    public static byte[] Png(byte fill, int length = 600)
    {
        byte[] bytes = new byte[length];
        Array.Fill(bytes, fill);
        s_pngHeader.CopyTo(bytes, 0);
        return bytes;
    }

    public static MultipartFormDataContent Form(params (byte[] Bytes, string FileName, string ContentType)[] files) =>
        Form("files", files);

    public static MultipartFormDataContent Form(string fieldName, params (byte[] Bytes, string FileName, string ContentType)[] files)
    {
        var form = new MultipartFormDataContent();
        foreach ((byte[] bytes, string fileName, string contentType) in files)
        {
            var part = new ByteArrayContent(bytes);
            part.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            form.Add(part, fieldName, fileName);
        }

        return form;
    }

    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string uri,
        HttpContent? content = null,
        string? ifMatch = null,
        string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, uri) { Content = content };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request);
    }

    public static Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client, HttpMethod method, string uri, object? body, string? ifMatch = null, string? idempotencyKey = null) =>
        SendAsync(client, method, uri, body is null ? null : JsonContent.Create(body), ifMatch, idempotencyKey);

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    public static async Task<string> DetailAsync(HttpResponseMessage response)
    {
        JsonElement problem = await ReadJsonAsync(response);
        return problem.TryGetProperty("detail", out JsonElement detail) ? detail.GetString() ?? string.Empty : string.Empty;
    }

    public Task<HttpClient> OwnerAsync() => AcceptanceApiSession.AuthenticateOwnerAsync(Factory);

    public Task<HttpClient> StaffAsync() =>
        AcceptanceApiSession.AuthenticateNewStaffAsync(Factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", StaffPassword);

    public async Task<Event> SeedEventAsync(string? name = null)
    {
        Event seeded = SocialSeed.NewEvent(name ?? $"Holiday Market {Guid.NewGuid():N}");
        await using PenguinPlankDbContext context = Factory.CreateContext();
        context.Events.Add(seeded);
        await context.SaveChangesAsync();
        return seeded;
    }

    public static async Task<Guid> CreateEventDraftAsync(HttpClient owner, Guid eventId)
    {
        using HttpResponseMessage created = await SendJsonAsync(
            owner,
            HttpMethod.Post,
            Route,
            new { sourceType = "Event", sourceId = eventId, template = "MarketAnnouncement" },
            idempotencyKey: Guid.NewGuid().ToString());
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        return (await ReadJsonAsync(created)).GetProperty("id").GetGuid();
    }

    public static async Task<(JsonElement Draft, string ETag)> GetDraftAsync(HttpClient client, Guid draftId)
    {
        using HttpResponseMessage response = await client.GetAsync($"{Route}/{draftId}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        string eTag = response.Headers.ETag?.Tag ?? throw new InvalidOperationException("The draft response has no ETag.");
        JsonElement draft = await ReadJsonAsync(response);
        Assert.Equal(eTag, draft.GetProperty("eTag").GetString());
        return (draft, eTag);
    }

    public static async Task<Guid[]> UploadAsync(
        HttpClient owner, Guid draftId, params (byte[] Bytes, string FileName, string ContentType)[] files)
    {
        using MultipartFormDataContent form = Form(files);
        using HttpResponseMessage response = await SendAsync(
            owner, HttpMethod.Post, $"{Route}/{draftId}/photos", form, idempotencyKey: Guid.NewGuid().ToString());
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return [.. (await ReadJsonAsync(response)).GetProperty("photoIds").EnumerateArray().Select(id => id.GetGuid())];
    }

    public static Guid[] PhotoIds(JsonElement draft) =>
        [.. draft.GetProperty("photos").EnumerateArray().Select(photo => photo.GetProperty("id").GetGuid())];

    /// <summary>Seeds a library PNG linked to the event, with its bytes in the media store, and returns the asset id.</summary>
    public async Task<Guid> SeedLibraryPhotoAsync(Guid eventId, byte[] bytes)
    {
        MediaAsset asset = SocialSeed.NewAsset("image/png", "Library caption");
        asset.StorageKey = Guid.NewGuid().ToString("N");
        asset.SizeBytes = bytes.Length;
        Directory.CreateDirectory(Factory.MediaRootPath);
        await File.WriteAllBytesAsync(Path.Combine(Factory.MediaRootPath, asset.StorageKey), bytes);
        await using PenguinPlankDbContext context = Factory.CreateContext();
        context.MediaAssets.Add(asset);
        await context.SaveChangesAsync();
        context.EventMedia.Add(new EventMedia { EventId = eventId, MediaAssetId = asset.Id, SortOrder = 0 });
        await context.SaveChangesAsync();
        return asset.Id;
    }
}
