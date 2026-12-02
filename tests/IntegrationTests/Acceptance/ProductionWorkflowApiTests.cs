using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of the <c>/api/v1/production-workflows</c> endpoints over the real HTTP pipeline and an
/// isolated SQL Server database: Owner-only writes, the required idempotency key and <c>If-Match</c>, the ETag
/// round trip, stage omission and reordering, and a stale edit returning 412 (requirements 3.1, 3.2).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ProductionWorkflowApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string Route = "/api/v1/production-workflows";

    private readonly AcceptanceApiFactory _factory;

    public ProductionWorkflowApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetWorkflows_SeededDefaultBoardTemplate_IsListedWithElevenOrderedStagesAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        JsonElement page = await GetJsonAsync(owner, $"{Route}?pageSize=200");

        JsonElement board = page.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("stages").GetArrayLength() == 11 && item.GetProperty("name").GetString()!.Contains("board", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Planned", board.GetProperty("stages")[0].GetProperty("name").GetString(), ignoreCase: true);
    }

    [Fact]
    public async Task PostWorkflow_RetryWithSameKey_ReturnsSameIdAndCreatesOneAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        string key = Guid.NewGuid().ToString();
        object body = NewBody($"Retry-{Guid.NewGuid():N}");

        using HttpResponseMessage first = await SendAsync(owner, HttpMethod.Post, Route, body, key, ifMatch: null);
        using HttpResponseMessage retry = await SendAsync(owner, HttpMethod.Post, Route, body, key, ifMatch: null);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal(
            (await ReadJsonAsync(first)).GetProperty("id").GetGuid(),
            (await ReadJsonAsync(retry)).GetProperty("id").GetGuid());
        Assert.Equal(first.Headers.Location, retry.Headers.Location);
    }

    [Fact]
    public async Task PostWorkflow_SameKeyChangedBody_ReturnsConflictAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        string key = Guid.NewGuid().ToString();
        using HttpResponseMessage first = await SendAsync(owner, HttpMethod.Post, Route, NewBody($"A-{Guid.NewGuid():N}"), key, null);

        using HttpResponseMessage conflict = await SendAsync(owner, HttpMethod.Post, Route, NewBody($"B-{Guid.NewGuid():N}"), key, null);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task PostWorkflow_MissingIdempotencyKey_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, Route, NewBody("NoKey"), idempotencyKey: null, ifMatch: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostWorkflow_NoStages_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await SendAsync(
            owner,
            HttpMethod.Post,
            Route,
            new { name = "Empty", stages = Array.Empty<object>() },
            Guid.NewGuid().ToString(),
            ifMatch: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostWorkflow_AsStaff_ReturnsForbiddenAsync()
    {
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, NewEmail(), Password);

        using HttpResponseMessage response = await SendAsync(staff, HttpMethod.Post, Route, NewBody("Staff"), Guid.NewGuid().ToString(), null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetWorkflows_AsStaff_IsAllowedAsync()
    {
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, NewEmail(), Password);

        using HttpResponseMessage response = await staff.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task PutWorkflow_AsStaff_ReturnsForbiddenAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid id, string eTag, _) = await CreateAsync(owner);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, NewEmail(), Password);

        using HttpResponseMessage response = await SendAsync(staff, HttpMethod.Put, $"{Route}/{id}", NewBody("Staff edit"), null, eTag);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PutWorkflow_MissingIfMatch_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid id, _, _) = await CreateAsync(owner);

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Put, $"{Route}/{id}", NewBody("Edit"), null, ifMatch: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PutWorkflow_OmitReorderAndSetWait_PersistsAndReturnsNewETagAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid id, string eTag, JsonElement created) = await CreateAsync(owner);
        JsonElement stages = created.GetProperty("stages");
        Guid glue = stages[0].GetProperty("stageId").GetGuid();
        Guid sand = stages[2].GetProperty("stageId").GetGuid();

        using HttpResponseMessage response = await SendAsync(
            owner,
            HttpMethod.Put,
            $"{Route}/{id}",
            new
            {
                name = created.GetProperty("name").GetString(),
                stages = new object[]
                {
                    new { stageId = sand, name = "Sand", expectedWaitHours = 12 },
                    new { stageId = glue, name = "Glue-up" },
                },
            },
            null,
            eTag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        JsonElement after = await GetJsonAsync(owner, $"{Route}/{id}");
        Assert.Equal(2, after.GetProperty("stages").GetArrayLength());
        Assert.Equal(sand, after.GetProperty("stages")[0].GetProperty("stageId").GetGuid());
        Assert.Equal(12, after.GetProperty("stages")[0].GetProperty("expectedWaitHours").GetInt32());
        Assert.False(after.GetProperty("stages")[1].TryGetProperty("expectedWaitHours", out _));
        Assert.NotEqual(created.GetProperty("eTag").GetString(), after.GetProperty("eTag").GetString());
    }

    [Fact]
    public async Task PutWorkflow_StaleIfMatch_ReturnsPreconditionFailedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid id, string eTag, JsonElement created) = await CreateAsync(owner);
        object edit = new
        {
            name = created.GetProperty("name").GetString(),
            stages = new object[] { new { stageId = created.GetProperty("stages")[0].GetProperty("stageId").GetGuid(), name = "Renamed" } },
        };
        using HttpResponseMessage first = await SendAsync(owner, HttpMethod.Put, $"{Route}/{id}", edit, null, eTag);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        using HttpResponseMessage stale = await SendAsync(owner, HttpMethod.Put, $"{Route}/{id}", edit, null, eTag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
    }

    [Fact]
    public async Task GetWorkflow_Unknown_ReturnsNotFoundAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await owner.GetAsync($"{Route}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetWorkflow_ExposesETagHeaderMatchingBodyTokenAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid id, _, _) = await CreateAsync(owner);

        using HttpResponseMessage response = await owner.GetAsync($"{Route}/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string token = (await ReadJsonAsync(response)).GetProperty("eTag").GetString()!;
        Assert.Equal(token, response.Headers.ETag!.Tag);
    }

    private static string NewEmail() => $"staff-{Guid.NewGuid():N}@penguinplank.test";

    private static object NewBody(string name) =>
        new
        {
            name,
            stages = new object[]
            {
                new { name = "Glue-up" },
                new { name = "Cure", expectedWaitHours = 24 },
                new { name = "Sand" },
            },
        };

    private static async Task<(Guid Id, string ETag, JsonElement Body)> CreateAsync(HttpClient owner)
    {
        using HttpResponseMessage response = await SendAsync(
            owner,
            HttpMethod.Post,
            Route,
            NewBody($"Template-{Guid.NewGuid():N}"),
            Guid.NewGuid().ToString(),
            ifMatch: null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Guid id = (await ReadJsonAsync(response)).GetProperty("id").GetGuid();

        using HttpResponseMessage read = await owner.GetAsync($"{Route}/{id}");
        JsonElement body = await ReadJsonAsync(read);
        return (id, body.GetProperty("eTag").GetString()!, body);
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string uri,
        object body,
        string? idempotencyKey,
        string? ifMatch)
    {
        using HttpRequestMessage request = new(method, uri) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (ifMatch is not null)
        {
            // The body token is already a quoted strong ETag, so it is sent as the header value unchanged.
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string uri)
    {
        using HttpResponseMessage response = await client.GetAsync(uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }
}
