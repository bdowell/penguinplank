using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Infrastructure.Persistence;
using static IntegrationTests.Acceptance.ImportSqlHarness;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Requirement 19.4 over the real HTTP pipeline and real SQL Server: every catalog import route answers 401 to an
/// anonymous caller and 403 to Staff, and a mutation without an Idempotency-Key, a CSRF token, or (for decisions) a
/// current If-Match is rejected. An upload over the size limit is answered with 413.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ImportApiGuardTests
{
    private const string Root = "/api/v1/catalog-imports";
    private const string CsrfHeader = "X-CSRF-TOKEN";
    private const string StaffPassword = "Staff!Password#2025x";
    private const string DecisionsBody = """{"includeArchived":false,"typeTracking":[],"acceptedSuggestionRecordNumbers":[],"declinedSuggestionRecordNumbers":[],"selectionOverrides":{}}""";
    private const string ApplyBody = """{"expectedCreateRows":1,"expectedUpdateRows":0}""";

    private readonly AcceptanceApiFactory _factory;
    private readonly ImportSqlHarness _harness;

    public ImportApiGuardTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
        _harness = new ImportSqlHarness(factory);
    }

    public static TheoryData<string, string> ImportRoutes => new()
    {
        { "POST", $"{Root}/previews?connectionId=00000000-0000-0000-0000-000000000001&unitOfMeasure=each" },
        { "GET", $"{Root}/previews/00000000-0000-0000-0000-000000000002" },
        { "GET", $"{Root}/previews/00000000-0000-0000-0000-000000000002/rows" },
        { "PUT", $"{Root}/previews/00000000-0000-0000-0000-000000000002/decisions" },
        { "GET", $"{Root}/previews/00000000-0000-0000-0000-000000000002/report" },
        { "POST", $"{Root}/previews/00000000-0000-0000-0000-000000000002/apply" },
        { "GET", $"{Root}/runs/00000000-0000-0000-0000-000000000003" },
    };

    [Theory]
    [MemberData(nameof(ImportRoutes))]
    public async Task ImportRoute_Anonymous_Returns401Async(string method, string route)
    {
        using HttpClient anonymous = _factory.CreateApiClient();

        // A valid CSRF token and headers are sent so that only authentication can reject the request.
        using HttpResponseMessage response = await SendAsync(anonymous, method, route, Mutation(method, route), csrf: true, key: true, ifMatch: "\"1\"");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ImportRoutes))]
    public async Task ImportRoute_Staff_Returns403Async(string method, string route)
    {
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory, $"staff-{NewToken()}@penguinplank.test", StaffPassword);

        using HttpResponseMessage response = await SendAsync(staff, method, route, Mutation(method, route), csrf: true, key: true, ifMatch: "\"1\"");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Upload_WithoutIdempotencyKey_IsRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid connectionId = await _harness.SeedConnectionAsync();

        using HttpResponseMessage response = await SendAsync(owner, "POST", UploadRoute(connectionId), Csv(), csrf: true, key: false);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Idempotency-Key");
    }

    [Fact]
    public async Task Upload_WithoutCsrfToken_IsRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid connectionId = await _harness.SeedConnectionAsync();

        using HttpResponseMessage response = await SendAsync(owner, "POST", UploadRoute(connectionId), Csv(), csrf: false, key: true);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "CSRF");
    }

    [Fact]
    public async Task Upload_OverTheSizeLimit_Returns413AndStoresNoPreviewAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid connectionId = await _harness.SeedConnectionAsync();
        int limit = _factory.Services.GetRequiredService<CatalogImportOptions>().MaxFileBytes;
        using HttpContent oversized = new ByteArrayContent(new byte[limit + 1]);
        oversized.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        await using PenguinPlankDbContext before = _factory.CreateContext();
        int previewsBefore = await before.ImportPreviews.CountAsync();

        using HttpResponseMessage response = await SendAsync(owner, "POST", UploadRoute(connectionId), oversized, csrf: true, key: true);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        await using PenguinPlankDbContext after = _factory.CreateContext();
        Assert.Equal(previewsBefore, await after.ImportPreviews.CountAsync());
    }

    [Fact]
    public async Task Decisions_WithoutIfMatch_IsRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid previewId, _) = await UploadAsync(owner);

        using HttpResponseMessage response = await SendAsync(owner, "PUT", DecisionsRoute(previewId), Json(DecisionsBody), csrf: true, key: true);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "If-Match");
    }

    [Fact]
    public async Task Decisions_WithoutIdempotencyKey_IsRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid previewId, string eTag) = await UploadAsync(owner);

        using HttpResponseMessage response = await SendAsync(owner, "PUT", DecisionsRoute(previewId), Json(DecisionsBody), csrf: true, key: false, ifMatch: eTag);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Idempotency-Key");
    }

    [Fact]
    public async Task Decisions_WithoutCsrfToken_IsRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid previewId, string eTag) = await UploadAsync(owner);

        using HttpResponseMessage response = await SendAsync(owner, "PUT", DecisionsRoute(previewId), Json(DecisionsBody), csrf: false, key: true, ifMatch: eTag);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "CSRF");
    }

    [Fact]
    public async Task Decisions_WithStaleIfMatch_IsRefusedAndKeepsTheStoredDecisionsAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid previewId, string firstETag) = await UploadAsync(owner);
        string changed = DecisionsBody.Replace("\"includeArchived\":false", "\"includeArchived\":true", StringComparison.Ordinal);
        using HttpResponseMessage accepted = await SendAsync(owner, "PUT", DecisionsRoute(previewId), Json(changed), csrf: true, key: true, ifMatch: firstETag);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        using HttpResponseMessage stale = await SendAsync(owner, "PUT", DecisionsRoute(previewId), Json(DecisionsBody), csrf: true, key: true, ifMatch: firstETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using HttpResponseMessage read = await owner.GetAsync($"{Root}/previews/{previewId}");
        Assert.True((await ReadJsonAsync(read)).GetProperty("includeArchived").GetBoolean());
    }

    [Fact]
    public async Task Apply_WithoutIdempotencyKey_IsRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await SendAsync(owner, "POST", ApplyRoute(Guid.NewGuid()), Json(ApplyBody), csrf: true, key: false);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Idempotency-Key");
    }

    [Fact]
    public async Task Apply_WithoutCsrfToken_IsRejectedAndAppliesNothingAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid previewId, _) = await UploadAsync(owner);
        TableCounts before = await _harness.CountAsync();

        using HttpResponseMessage response = await SendAsync(owner, "POST", ApplyRoute(previewId), Json(ApplyBody), csrf: false, key: true);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "CSRF");
        Assert.Equal(before, await _harness.CountAsync());
    }

    [Fact]
    public async Task Run_AfterAnApplyOverHttp_ReturnsTheRunAndUnknownRunReturns404Async()
    {
        // Regression: the run lookup used a query EF Core could not translate, so this read faulted.
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        string token = NewToken();
        (Guid previewId, _, int creates) = await UploadAsync(owner, BuildCsv(
            new CsvProduct($"tray-{token}", $"Tray {token}", "<p>One</p>", "Tray", [new CsvVariant(string.Empty, $"TRAY-{token}", 12m)])));
        using HttpResponseMessage applied = await SendAsync(
            owner, "POST", ApplyRoute(previewId), Json($$"""{"expectedCreateRows":{{creates}},"expectedUpdateRows":0}"""), csrf: true, key: true);
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        Guid runId = (await ReadJsonAsync(applied)).GetProperty("runId").GetGuid();

        using HttpResponseMessage run = await owner.GetAsync($"{Root}/runs/{runId}");
        using HttpResponseMessage unknown = await owner.GetAsync($"{Root}/runs/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        JsonElement body = await ReadJsonAsync(run);
        Assert.Equal(runId, body.GetProperty("runId").GetGuid());
        Assert.Equal(previewId, body.GetProperty("previewId").GetGuid());
        Assert.Equal(1, body.GetProperty("productsCreated").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    private static string UploadRoute(Guid connectionId) =>
        $"{Root}/previews?connectionId={connectionId}&unitOfMeasure=each&fileName=export.csv";

    private static string DecisionsRoute(Guid previewId) => $"{Root}/previews/{previewId}/decisions";

    private static string ApplyRoute(Guid previewId) => $"{Root}/previews/{previewId}/apply";

    private static HttpContent? Mutation(string method, string route)
    {
        if (route.EndsWith("/apply", StringComparison.Ordinal))
        {
            return Json(ApplyBody);
        }

        if (route.EndsWith("/decisions", StringComparison.Ordinal))
        {
            return Json(DecisionsBody);
        }

        return method == "POST" ? Csv() : null;
    }

    private static StringContent Json(string text) => new StringContent(text, Encoding.UTF8, "application/json");

    private static ByteArrayContent Csv()
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(BuildCsv(
            new CsvProduct("h", "T", "<p>d</p>", "Tray", [new CsvVariant(string.Empty, $"G-{NewToken()}", 3m)]))));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return content;
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        string method,
        string route,
        HttpContent? content,
        bool csrf = false,
        bool key = false,
        string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), route) { Content = content };
        if (csrf)
        {
            request.Headers.Add(CsrfHeader, await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        }

        if (key)
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request);
    }

    private async Task<(Guid PreviewId, string ETag)> UploadAsync(HttpClient owner)
    {
        (Guid previewId, string eTag, _) = await UploadAsync(owner, BuildCsv(
            new CsvProduct($"up-{NewToken()}", "Upload", "<p>d</p>", "Tray", [new CsvVariant(string.Empty, $"UP-{NewToken()}", 3m)])));
        return (previewId, eTag);
    }

    private async Task<(Guid PreviewId, string ETag, int Creates)> UploadAsync(HttpClient owner, string csv)
    {
        Guid connectionId = await _harness.SeedConnectionAsync();
        using var content = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        using HttpResponseMessage created = await SendAsync(owner, "POST", UploadRoute(connectionId), content, csrf: true, key: true);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        JsonElement preview = await ReadJsonAsync(created);
        return (preview.GetProperty("previewId").GetGuid(), preview.GetProperty("eTag").GetString()!, preview.GetProperty("selectedCreateCount").GetInt32());
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string mentions)
    {
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"Expected {(int)status} but got {(int)response.StatusCode}: {text}");
        Assert.Contains(mentions, text, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }
}
