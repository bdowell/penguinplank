using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of <c>/api/v1/events</c> over the real HTTP pipeline and an isolated SQL Server database:
/// creation with exactly one linked Event Location, idempotent retry, DST-aware time storage, validation
/// rejections, stale-ETag edits (412), legal and illegal status transitions, the Staff field exclusion, and list
/// filtering and paging (requirements 6.1 to 6.7, 6.11, 6.12, 15.4).
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class EventApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string Route = "/api/v1/events";

    private readonly AcceptanceApiFactory _factory;

    public EventApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostEvent_ValidBody_CreatesEventWithExactlyOneLinkedLocationAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, Route, NewBody(2030, 5, 2), idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Guid eventId = (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
        Assert.Equal($"{Route}/{eventId}", response.Headers.Location!.OriginalString);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Event stored = await verify.Events.SingleAsync(candidate => candidate.Id == eventId);
        Assert.Equal("Planned", stored.Status);
        Assert.Equal(PublicationState.Draft, stored.PublicationState);
        Assert.Equal("public words", stored.PublicDescription);
        Assert.Equal("internal words", stored.InternalDescription);
        Assert.Equal(25m, stored.ApplicationFee);
        Location location = await verify.Locations.SingleAsync(candidate => candidate.EventId == eventId);
        Assert.Equal(LocationType.Event, location.Type);
        Assert.Equal(EventLocationCodePolicy.ForEvent(eventId), location.LocationCode);
        Assert.True(location.ActiveFlag);
        Assert.False(await verify.InventoryBalances.AnyAsync(balance => balance.LocationId == location.Id));
    }

    [Fact]
    public async Task PostEvent_SummerAndWinterTimes_AreStoredWithTheEventZoneOffsetAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        Guid summer = await CreateAsync(owner, NewBody(2030, 7, 4));
        Guid winter = await CreateAsync(owner, NewBody(2030, 12, 5));

        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Event summerEvent = await verify.Events.SingleAsync(candidate => candidate.Id == summer);
        Event winterEvent = await verify.Events.SingleAsync(candidate => candidate.Id == winter);
        Assert.Equal(TimeSpan.FromHours(-7), summerEvent.StartDate.Offset);
        Assert.Equal(new DateTimeOffset(2030, 7, 4, 16, 0, 0, TimeSpan.Zero), summerEvent.StartDate.ToUniversalTime());
        Assert.Equal(TimeSpan.FromHours(-8), winterEvent.StartDate.Offset);
        Assert.Equal(TimeSpan.FromHours(-7), summerEvent.SetupTime!.Value.Offset);
    }

    [Fact]
    public async Task PostEvent_RetryWithSameKey_ReturnsSameIdAndCreatesOneEventAndLocationAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        string key = Guid.NewGuid().ToString();
        object body = NewBody(2030, 6, 1, name: $"Retry-{Guid.NewGuid():N}");

        using HttpResponseMessage first = await SendAsync(owner, HttpMethod.Post, Route, body, idempotencyKey: key);
        using HttpResponseMessage retry = await SendAsync(owner, HttpMethod.Post, Route, body, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Guid eventId = (await ReadJsonAsync(first)).GetProperty("id").GetGuid();
        Assert.Equal(eventId, (await ReadJsonAsync(retry)).GetProperty("id").GetGuid());
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal(1, await verify.Events.CountAsync(candidate => candidate.Id == eventId));
        Assert.Equal(1, await verify.Locations.CountAsync(candidate => candidate.EventId == eventId));
    }

    [Fact]
    public async Task PostEvent_SameKeyChangedBody_ReturnsConflictAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        string key = Guid.NewGuid().ToString();
        using HttpResponseMessage first = await SendAsync(owner, HttpMethod.Post, Route, NewBody(2030, 6, 2, name: "A"), idempotencyKey: key);

        using HttpResponseMessage conflict = await SendAsync(owner, HttpMethod.Post, Route, NewBody(2030, 6, 2, name: "B"), idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task PostEvent_MissingIdempotencyKey_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, Route, NewBody(2030, 6, 3), idempotencyKey: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostEvent_MissingCsrfToken_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        using HttpRequestMessage request = new(HttpMethod.Post, Route) { Content = JsonContent.Create(NewBody(2030, 6, 3)) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        using HttpResponseMessage response = await owner.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostEvent_AsStaff_ReturnsForbiddenAndWritesNothingAsync()
    {
        using HttpClient staff = await NewStaffAsync();
        string name = $"StaffAttempt-{Guid.NewGuid():N}";

        using HttpResponseMessage response = await SendAsync(staff, HttpMethod.Post, Route, NewBody(2030, 6, 4, name), idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.Events.AnyAsync(candidate => candidate.Name == name));
    }

    [Fact]
    public async Task PostEvent_Unauthenticated_ReturnsUnauthorizedAsync()
    {
        using HttpClient anonymous = _factory.CreateClient();

        using HttpResponseMessage response = await anonymous.PostAsJsonAsync(Route, new { });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PostEvent_EndBeforeStart_ReturnsBadRequestAndCreatesNoEventOrLocationAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        string name = $"BadRange-{Guid.NewGuid():N}";
        object body = new
        {
            name,
            venue = "Pier",
            timezone = "America/Los_Angeles",
            start = "2030-06-05T10:00:00",
            end = "2030-06-05T09:00:00",
        };

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, Route, body, idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.False(await verify.Events.AnyAsync(candidate => candidate.Name == name));
        Assert.False(await verify.Locations.AnyAsync(candidate => candidate.Name == name));
    }

    [Theory]
    [InlineData("missing-venue")]
    [InlineData("unknown-zone")]
    [InlineData("utc-marker")]
    [InlineData("setup-after-start")]
    [InlineData("load-out-before-end")]
    public async Task PostEvent_InvalidBody_ReturnsBadRequestAsync(string scenario)
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        object body = scenario switch
        {
            "missing-venue" => new { name = "N", timezone = "America/Los_Angeles", start = "2030-06-05T09:00:00", end = "2030-06-05T10:00:00" },
            "unknown-zone" => new { name = "N", venue = "V", timezone = "Mars/Olympus", start = "2030-06-05T09:00:00", end = "2030-06-05T10:00:00" },
            "utc-marker" => new { name = "N", venue = "V", timezone = "America/Los_Angeles", start = "2030-06-05T09:00:00Z", end = "2030-06-05T10:00:00" },
            "setup-after-start" => new { name = "N", venue = "V", timezone = "America/Los_Angeles", start = "2030-06-05T09:00:00", end = "2030-06-05T10:00:00", setup = "2030-06-05T09:30:00" },
            _ => new { name = "N", venue = "V", timezone = "America/Los_Angeles", start = "2030-06-05T09:00:00", end = "2030-06-05T10:00:00", loadOut = "2030-06-05T09:30:00" },
        };

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, Route, body, idempotencyKey: Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetEvent_AsOwner_IncludesFeesAndLocalTimesAndSendsETagAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateAsync(owner, NewBody(2030, 7, 4));

        using HttpResponseMessage response = await owner.GetAsync($"{Route}/{eventId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        JsonElement json = await ReadJsonAsync(response);
        Assert.Equal(25m, json.GetProperty("applicationFee").GetDecimal());
        Assert.Equal(100m, json.GetProperty("boothFee").GetDecimal());
        Assert.Equal("2030-07-04T09:00:00", json.GetProperty("start").GetString());
        Assert.Equal("Planned", json.GetProperty("status").GetString());
        Assert.Equal("Draft", json.GetProperty("publicationState").GetString());
        Assert.StartsWith(EventLocationCodePolicy.Prefix, json.GetProperty("locationCode").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetEvent_AsStaff_OmitsEveryOwnerOnlyFeeFieldAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateAsync(owner, NewBody(2030, 7, 5, applicationFee: 777.77m, boothFee: 888.88m));
        using HttpClient staff = await NewStaffAsync();

        using HttpResponseMessage single = await staff.GetAsync($"{Route}/{eventId}");
        using HttpResponseMessage list = await staff.GetAsync($"{Route}?startFrom=2030-07-05&startTo=2030-07-05");

        Assert.Equal(HttpStatusCode.OK, single.StatusCode);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        foreach (HttpResponseMessage response in new[] { single, list })
        {
            string raw = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("applicationFee", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("boothFee", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("777.77", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("888.88", raw, StringComparison.Ordinal);
        }

        Assert.Contains("Pier 39", await single.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetEvent_UnknownId_ReturnsNotFoundAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await owner.GetAsync($"{Route}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PatchEvent_CurrentETag_UpdatesEventAndReturnsNewETagAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateAsync(owner, NewBody(2030, 8, 1));
        string original = await ETagAsync(owner, eventId);

        using HttpResponseMessage response = await SendAsync(
            owner,
            HttpMethod.Patch,
            $"{Route}/{eventId}",
            NewBody(2030, 8, 1, name: "Renamed", boothFee: 150m),
            ifMatch: original);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        string updated = response.Headers.ETag!.Tag;
        Assert.NotEqual(original, updated);
        Assert.Equal(updated, await ETagAsync(owner, eventId));
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Event stored = await verify.Events.SingleAsync(candidate => candidate.Id == eventId);
        Assert.Equal("Renamed", stored.Name);
        Assert.Equal(150m, stored.BoothFee);
        Assert.Equal(1, await verify.Locations.CountAsync(candidate => candidate.EventId == eventId));
    }

    [Fact]
    public async Task PatchEvent_StaleETag_ReturnsPreconditionFailedAndLeavesEventUnchangedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateAsync(owner, NewBody(2030, 8, 2, name: "Original"));
        string original = await ETagAsync(owner, eventId);
        using HttpResponseMessage firstEdit = await SendAsync(
            owner, HttpMethod.Patch, $"{Route}/{eventId}", NewBody(2030, 8, 2, name: "Winner"), ifMatch: original);
        Assert.Equal(HttpStatusCode.NoContent, firstEdit.StatusCode);

        using HttpResponseMessage stale = await SendAsync(
            owner, HttpMethod.Patch, $"{Route}/{eventId}", NewBody(2030, 8, 2, name: "Loser"), ifMatch: original);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Contains("StaleVersion", await stale.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal("Winner", (await verify.Events.SingleAsync(candidate => candidate.Id == eventId)).Name);
    }

    [Fact]
    public async Task PatchEvent_MissingIfMatch_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateAsync(owner, NewBody(2030, 8, 3));

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Patch, $"{Route}/{eventId}", NewBody(2030, 8, 3, name: "X"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PatchEvent_InvalidDates_ReturnsBadRequestAndLeavesEventUnchangedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateAsync(owner, NewBody(2030, 8, 4, name: "Keep"));
        string etag = await ETagAsync(owner, eventId);
        object bad = new
        {
            name = "Changed",
            venue = "V",
            timezone = "America/Los_Angeles",
            start = "2030-08-04T10:00:00",
            end = "2030-08-04T09:00:00",
        };

        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Patch, $"{Route}/{eventId}", bad, ifMatch: etag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(etag, await ETagAsync(owner, eventId));
    }

    [Fact]
    public async Task PatchEvent_AsStaff_ReturnsForbiddenAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateAsync(owner, NewBody(2030, 8, 5));
        string etag = await ETagAsync(owner, eventId);
        using HttpClient staff = await NewStaffAsync();

        using HttpResponseMessage response = await SendAsync(staff, HttpMethod.Patch, $"{Route}/{eventId}", NewBody(2030, 8, 5, name: "X"), ifMatch: etag);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PatchEvent_UnknownEvent_ReturnsNotFoundAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await SendAsync(
            owner, HttpMethod.Patch, $"{Route}/{Guid.NewGuid()}", NewBody(2030, 8, 6), ifMatch: "\"AAAAAAAAB9E=\"");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PostStatus_LegalTransitionByStaff_ChangesStatusAndReturnsNewETagAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateAsync(owner, NewBody(2030, 9, 1));
        string etag = await ETagAsync(owner, eventId);
        using HttpClient staff = await NewStaffAsync();

        using HttpResponseMessage response = await SendAsync(
            staff, HttpMethod.Post, $"{Route}/{eventId}/status", new { status = "Applied" }, ifMatch: etag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotEqual(etag, response.Headers.ETag!.Tag);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal("Applied", (await verify.Events.SingleAsync(candidate => candidate.Id == eventId)).Status);
    }

    [Fact]
    public async Task PostStatus_IllegalTransition_ReturnsConflictAndLeavesEventUnchangedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateAsync(owner, NewBody(2030, 9, 2));
        string etag = await ETagAsync(owner, eventId);

        using HttpResponseMessage response = await SendAsync(
            owner, HttpMethod.Post, $"{Route}/{eventId}/status", new { status = "Closed" }, ifMatch: etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("IllegalStateTransition", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(etag, await ETagAsync(owner, eventId));
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal("Planned", (await verify.Events.SingleAsync(candidate => candidate.Id == eventId)).Status);
    }

    [Fact]
    public async Task PostStatus_StaleETag_ReturnsPreconditionFailedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateAsync(owner, NewBody(2030, 9, 3));
        string original = await ETagAsync(owner, eventId);
        using HttpResponseMessage first = await SendAsync(
            owner, HttpMethod.Post, $"{Route}/{eventId}/status", new { status = "Applied" }, ifMatch: original);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        using HttpResponseMessage stale = await SendAsync(
            owner, HttpMethod.Post, $"{Route}/{eventId}/status", new { status = "Accepted" }, ifMatch: original);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        await using PenguinPlankDbContext verify = _factory.CreateContext();
        Assert.Equal("Applied", (await verify.Events.SingleAsync(candidate => candidate.Id == eventId)).Status);
    }

    [Fact]
    public async Task PostStatus_UnknownStatusName_ReturnsBadRequestAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid eventId = await CreateAsync(owner, NewBody(2030, 9, 4));
        string etag = await ETagAsync(owner, eventId);

        using HttpResponseMessage response = await SendAsync(
            owner, HttpMethod.Post, $"{Route}/{eventId}/status", new { status = "Archived" }, ifMatch: etag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ListEvents_DateRangeStatusSortAndPaging_FiltersSortsAndCountsAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        string token = Guid.NewGuid().ToString("N");
        Guid early = await CreateAsync(owner, NewBody(2041, 3, 1, name: $"List-{token}-A"));
        Guid middle = await CreateAsync(owner, NewBody(2041, 3, 10, name: $"List-{token}-B"));
        Guid late = await CreateAsync(owner, NewBody(2041, 3, 20, name: $"List-{token}-C"));
        await CreateAsync(owner, NewBody(2041, 4, 5, name: $"List-{token}-OutOfRange"));
        string middleEtag = await ETagAsync(owner, middle);
        using HttpResponseMessage applied = await SendAsync(
            owner, HttpMethod.Post, $"{Route}/{middle}/status", new { status = "Applied" }, ifMatch: middleEtag);
        Assert.Equal(HttpStatusCode.NoContent, applied.StatusCode);

        JsonElement all = await GetJsonAsync(owner, $"{Route}?startFrom=2041-03-01&startTo=2041-03-31");
        JsonElement pageOne = await GetJsonAsync(owner, $"{Route}?startFrom=2041-03-01&startTo=2041-03-31&pageSize=2");
        JsonElement pageTwo = await GetJsonAsync(owner, $"{Route}?startFrom=2041-03-01&startTo=2041-03-31&pageSize=2&page=2");
        JsonElement descending = await GetJsonAsync(owner, $"{Route}?startFrom=2041-03-01&startTo=2041-03-31&desc=true");
        JsonElement byStatus = await GetJsonAsync(owner, $"{Route}?startFrom=2041-03-01&startTo=2041-03-31&status=Applied");
        JsonElement oversized = await GetJsonAsync(owner, $"{Route}?startFrom=2041-03-01&startTo=2041-03-31&pageSize=5000");

        Assert.Equal([early, middle, late], IdsOf(all));
        Assert.Equal(3, all.GetProperty("totalCount").GetInt64());
        Assert.Equal([early, middle], IdsOf(pageOne));
        Assert.Equal(3, pageOne.GetProperty("totalCount").GetInt64());
        Assert.Equal([late], IdsOf(pageTwo));
        Assert.Equal([late, middle, early], IdsOf(descending));
        Assert.Equal([middle], IdsOf(byStatus));
        Assert.Equal(1, byStatus.GetProperty("totalCount").GetInt64());
        Assert.Equal(200, oversized.GetProperty("pageSize").GetInt32());
    }

    [Theory]
    [InlineData("status=Bogus")]
    [InlineData("sort=venue")]
    [InlineData("startFrom=2041-05-01&startTo=2041-04-01")]
    public async Task ListEvents_InvalidQuery_ReturnsBadRequestAsync(string query)
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await owner.GetAsync($"{Route}?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static Guid[] IdsOf(JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("eventId").GetGuid())];

    private static object NewBody(
        int year,
        int month,
        int day,
        string? name = null,
        decimal applicationFee = 25m,
        decimal boothFee = 100m)
    {
        string date = new DateOnly(year, month, day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return new
        {
            name = name ?? $"Market-{Guid.NewGuid():N}",
            venue = "Pier 39",
            address = "1 Embarcadero",
            timezone = "America/Los_Angeles",
            start = $"{date}T09:00:00",
            end = $"{date}T17:00:00",
            setup = $"{date}T07:00:00",
            loadOut = $"{date}T18:00:00",
            applicationStatus = "Submitted",
            applicationFee,
            boothFee,
            notes = "bring tent",
            internalDescription = "internal words",
            publicDescription = "public words",
        };
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        object body,
        string? idempotencyKey = null,
        string? ifMatch = null)
    {
        using HttpRequestMessage request = new(method, url) { Content = JsonContent.Create(body) };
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

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        using HttpResponseMessage response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static async Task<Guid> CreateAsync(HttpClient owner, object body)
    {
        using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, Route, body, idempotencyKey: Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<string> ETagAsync(HttpClient client, Guid eventId)
    {
        using HttpResponseMessage response = await client.GetAsync($"{Route}/{eventId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    private Task<HttpClient> NewStaffAsync() =>
        AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);
}
