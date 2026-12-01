using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using IntegrationTests.Acceptance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Domain.Media;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Media;

/// <summary>
/// Verifies decision D10 of the catalog-csv-import spec (requirements 13.4, 14.10, 19.4) for the
/// mutating media routes: the multipart upload <c>POST /api/v1/media</c> and the metadata
/// <c>PATCH /api/v1/media/{id}</c> validate the CSRF (antiforgery) token before doing any work.
/// </summary>
/// <remarks>
/// <para>
/// A request without a valid token is rejected with the existing 400 ProblemDetails and changes
/// nothing: no <c>MediaAsset</c> row, no file under the store root, and unchanged metadata. A
/// request with a valid token fetched from <c>GET /auth/csrf</c> after sign-in is accepted for both
/// Owner and Staff. An anonymous caller still receives 401 before the CSRF check, and the media
/// <c>GET</c> routes need no token. The media routes have no <c>PUT</c> or <c>DELETE</c> today, so
/// none is tested.
/// </para>
/// <para>
/// The tests drive the real API in-process against an isolated real SQL Server database built from
/// the actual migrations (coding-standards §7).
/// </para>
/// </remarks>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class MediaCsrfTests
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";
    private const string StaffPassword = "Staff!Password#2025";
    private const string InvalidToken = "not-a-valid-csrf-token";
    private const string PngContentType = "image/png";

    // A valid 1x1 PNG: it carries the PNG magic-byte signature the upload policy requires.
    private static readonly byte[] s_pngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private readonly AcceptanceApiFactory _factory;

    public MediaCsrfTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    /// <summary>The mutating media routes protected by the CSRF guard.</summary>
    public enum MediaRoute
    {
        Upload,
        UpdateMetadata,
    }

    /// <summary>How the CSRF token is presented on a request.</summary>
    public enum TokenMode
    {
        Missing,
        Invalid,
    }

    /// <summary>Every route and role combination for the success case.</summary>
    public static TheoryData<string, MediaRoute> AcceptedCases
    {
        get
        {
            TheoryData<string, MediaRoute> data = [];
            foreach (string role in new[] { "Owner", "Staff" })
            {
                foreach (MediaRoute route in Enum.GetValues<MediaRoute>())
                {
                    data.Add(role, route);
                }
            }

            return data;
        }
    }

    /// <summary>Every route, role, and bad-token combination for the rejection case.</summary>
    public static TheoryData<string, MediaRoute, TokenMode> RejectedCases
    {
        get
        {
            TheoryData<string, MediaRoute, TokenMode> data = [];
            foreach (string role in new[] { "Owner", "Staff" })
            {
                foreach (MediaRoute route in Enum.GetValues<MediaRoute>())
                {
                    foreach (TokenMode mode in Enum.GetValues<TokenMode>())
                    {
                        data.Add(role, route, mode);
                    }
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(RejectedCases))]
    public async Task MutatingRoute_WithoutValidCsrfToken_IsRejectedAndChangesNothingAsync(
        string role,
        MediaRoute route,
        TokenMode tokenMode)
    {
        // Arrange
        using HttpClient client = await SignInAsync(role);
        Guid assetId = await SeedAssetAsync();
        MediaSnapshot before = await TakeSnapshotAsync(assetId);
        string? token = tokenMode == TokenMode.Invalid ? InvalidToken : null;

        // Act
        using HttpRequestMessage request = BuildRequest(route, assetId, token);
        using HttpResponseMessage response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonElement problem = await ReadJsonAsync(response);
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.Contains("CSRF", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(before, await TakeSnapshotAsync(assetId));
    }

    [Theory]
    [MemberData(nameof(AcceptedCases))]
    public async Task MutatingRoute_WithValidCsrfToken_SucceedsAsync(string role, MediaRoute route)
    {
        // Arrange
        using HttpClient client = await SignInAsync(role);
        Guid assetId = await SeedAssetAsync();
        string token = await AcceptanceApiSession.FetchCsrfTokenAsync(client);

        // Act
        using HttpRequestMessage request = BuildRequest(route, assetId, token);
        using HttpResponseMessage response = await client.SendAsync(request);

        // Assert
        HttpStatusCode expected = route == MediaRoute.Upload ? HttpStatusCode.Created : HttpStatusCode.OK;
        Assert.True(
            response.StatusCode == expected,
            $"Expected {expected} but received {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    [Theory]
    [InlineData(MediaRoute.Upload)]
    [InlineData(MediaRoute.UpdateMetadata)]
    public async Task MutatingRoute_Anonymous_ReturnsUnauthorizedAsync(MediaRoute route)
    {
        // Arrange
        using HttpClient anonymous = _factory.CreateApiClient();
        Guid assetId = await SeedAssetAsync();
        MediaSnapshot before = await TakeSnapshotAsync(assetId);

        // Act
        using HttpRequestMessage request = BuildRequest(route, assetId, token: null);
        using HttpResponseMessage response = await anonymous.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(before, await TakeSnapshotAsync(assetId));
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("Staff")]
    public async Task MediaReadRoutes_WithoutCsrfToken_SucceedAsync(string role)
    {
        // Arrange: upload with a valid token, then read without sending any token.
        using HttpClient client = await SignInAsync(role);
        string token = await AcceptanceApiSession.FetchCsrfTokenAsync(client);
        using HttpRequestMessage upload = BuildRequest(MediaRoute.Upload, Guid.Empty, token);
        using HttpResponseMessage uploaded = await client.SendAsync(upload);
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        Guid assetId = (await ReadJsonAsync(uploaded)).GetProperty("mediaAssetId").GetGuid();

        // Act
        using HttpResponseMessage metadata = await client.GetAsync($"/api/v1/media/{assetId}");
        using HttpResponseMessage content = await client.GetAsync($"/api/v1/media/{assetId}/content");

        // Assert
        Assert.Equal(HttpStatusCode.OK, metadata.StatusCode);
        Assert.Equal(HttpStatusCode.OK, content.StatusCode);
        Assert.Equal(s_pngBytes, await content.Content.ReadAsByteArrayAsync());
    }

    private static HttpRequestMessage BuildRequest(MediaRoute route, Guid assetId, string? token)
    {
        HttpRequestMessage request = route switch
        {
            MediaRoute.Upload => BuildUploadRequest(),
            MediaRoute.UpdateMetadata => new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/media/{assetId}")
            {
                Content = JsonContent.Create(new
                {
                    caption = "Changed by CSRF test",
                    role = "Gallery",
                    sortOrder = 7,
                    visibility = "PublicApproved",
                }),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(route), route, "Unknown media route."),
        };

        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (token is not null)
        {
            request.Headers.Add(CsrfHeaderName, token);
        }

        return request;
    }

    private static HttpRequestMessage BuildUploadRequest()
    {
        ByteArrayContent file = new(s_pngBytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(PngContentType);
        MultipartFormDataContent form = new() { { file, "file", "pixel.png" } };
        return new HttpRequestMessage(HttpMethod.Post, "/api/v1/media") { Content = form };
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private async Task<HttpClient> SignInAsync(string role) => role == "Owner"
        ? await AcceptanceApiSession.AuthenticateOwnerAsync(_factory)
        : await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            StaffPassword);

    private async Task<Guid> SeedAssetAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();

        MediaAsset asset = new()
        {
            Id = Guid.NewGuid(),
            StorageKey = $"csrf-seed-{Guid.NewGuid():N}",
            MimeType = PngContentType,
            SizeBytes = s_pngBytes.Length,
            Checksum = new string('0', 64),
            Caption = "Seeded caption",
            Role = "Primary",
            SortOrder = 1,
            Visibility = MediaVisibility.Private,
        };

        context.MediaAssets.Add(asset);
        await context.SaveChangesAsync();
        return asset.Id;
    }

    private async Task<MediaSnapshot> TakeSnapshotAsync(Guid assetId)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();

        MediaAsset asset = await context.MediaAssets.AsNoTracking().SingleAsync(a => a.Id == assetId);
        return new MediaSnapshot(
            await context.MediaAssets.CountAsync(),
            CountStoredFiles(),
            asset.Caption,
            asset.Role,
            asset.SortOrder,
            asset.Visibility);
    }

    private int CountStoredFiles()
    {
        string root = _factory.Services.GetRequiredService<IConfiguration>()["FileStore:RootPath"]
            ?? throw new InvalidOperationException("FileStore:RootPath is not configured.");
        return Directory.Exists(root)
            ? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Count()
            : 0;
    }

    private sealed record MediaSnapshot(
        int AssetCount,
        int StoredFileCount,
        string? Caption,
        string? Role,
        int SortOrder,
        MediaVisibility Visibility);
}
