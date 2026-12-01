using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Integrations;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Owner integration management endpoints (task 13.3; requirements R11 / 3.4, 3.12, 3.13) driven
/// through the real API against real SQL Server: the paged sync-run list, the filterable mapping
/// list, and 404 for pause and resume of an unknown connection.
/// </summary>
/// <remarks>
/// Each test seeds its own connection (and filters by it) so rows left by other tests in the shared
/// database cannot change the expected page contents.
/// </remarks>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class IntegrationManagementApiTests
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";
    private const string IntegrationsRoot = "/api/v1/integrations";

    private readonly AcceptanceApiFactory _factory;

    public IntegrationManagementApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ListSyncRuns_ForConnection_PagesNewestFirstAsync()
    {
        // Arrange: five runs started one minute apart; the newest has the highest index.
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid connectionId = await SeedConnectionAsync("Shopify");
        DateTimeOffset start = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        List<Guid> runIds = await SeedRunsAsync(connectionId, start, count: 5);
        Guid otherConnection = await SeedConnectionAsync("Etsy");
        await SeedRunsAsync(otherConnection, start, count: 2);

        // Act
        PagedResponse<SyncRunResponse> first = await GetPageAsync<SyncRunResponse>(
            owner, $"/sync-runs?connectionId={connectionId}&page=1&pageSize=2");
        PagedResponse<SyncRunResponse> second = await GetPageAsync<SyncRunResponse>(
            owner, $"/sync-runs?connectionId={connectionId}&page=2&pageSize=2");
        PagedResponse<SyncRunResponse> last = await GetPageAsync<SyncRunResponse>(
            owner, $"/sync-runs?connectionId={connectionId}&page=3&pageSize=2");

        // Assert: newest first across pages, totals count only the filtered connection.
        Assert.Equal(5, first.TotalCount);
        Assert.Equal([runIds[4], runIds[3]], first.Items.Select(run => run.Id));
        Assert.Equal([runIds[2], runIds[1]], second.Items.Select(run => run.Id));
        Assert.Equal([runIds[0]], last.Items.Select(run => run.Id));
        Assert.All(first.Items, run => Assert.Equal(connectionId, run.ConnectionId));
    }

    [Theory]
    [InlineData(100000, PenguinPlank.Application.Common.PageRequest.MaximumPageSize)]
    [InlineData(0, PenguinPlank.Application.Common.PageRequest.DefaultPageSize)]
    public async Task ListSyncRuns_OutOfRangePageSize_IsClampedAsync(int requested, int expected)
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid connectionId = await SeedConnectionAsync("Shopify");

        PagedResponse<SyncRunResponse> page = await GetPageAsync<SyncRunResponse>(
            owner, $"/sync-runs?connectionId={connectionId}&pageSize={requested}");

        Assert.Equal(expected, page.PageSize);
        Assert.Equal(1, page.PageNumber);
    }

    [Fact]
    public async Task ListSyncRuns_WithoutConnection_ListsRunsOfEveryConnectionAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid first = await SeedConnectionAsync("Shopify");
        Guid second = await SeedConnectionAsync("Etsy");
        DateTimeOffset start = DateTimeOffset.UtcNow.AddYears(1);
        List<Guid> firstRuns = await SeedRunsAsync(first, start, count: 1);
        List<Guid> secondRuns = await SeedRunsAsync(second, start.AddMinutes(1), count: 1);

        PagedResponse<SyncRunResponse> page = await GetPageAsync<SyncRunResponse>(owner, "/sync-runs?pageSize=200");

        Guid[] ids = [.. page.Items.Select(run => run.Id)];
        Assert.Contains(firstRuns[0], ids);
        Assert.Contains(secondRuns[0], ids);
        Assert.True(Array.IndexOf(ids, secondRuns[0]) < Array.IndexOf(ids, firstRuns[0]));
    }

    [Fact]
    public async Task GetSyncRunSummary_UnknownConnection_Returns404NotFoundCodeAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await owner.GetAsync(
            $"{IntegrationsRoot}/sync-runs/summary?connectionId={Guid.NewGuid()}");

        await AssertNotFoundProblemAsync(response);
    }

    [Fact]
    public async Task GetSyncRunSummary_KnownConnection_ReturnsHeadlineFiguresAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid connectionId = await SeedConnectionAsync("Shopify");

        using HttpResponseMessage response = await owner.GetAsync(
            $"{IntegrationsRoot}/sync-runs/summary?connectionId={connectionId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        SyncRunSummaryResponse? summary = await response.Content.ReadFromJsonAsync<SyncRunSummaryResponse>();
        Assert.Equal(connectionId, summary!.ConnectionId);
        Assert.False(summary.IsPaused);
    }

    [Fact]
    public async Task ListMappings_FilteredByConnectionAndOwnerType_ReturnsOnlyMatchesAsync()
    {
        // Arrange
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid connectionId, string account) = await SeedConnectionWithAccountAsync("Shopify");
        (Guid otherConnection, string otherAccount) = await SeedConnectionWithAccountAsync("Shopify");
        await SeedMappingAsync(connectionId, "Shopify", account, "a-1", "ProductVariant");
        await SeedMappingAsync(connectionId, "Shopify", account, "a-2", "ProductVariant");
        await SeedMappingAsync(connectionId, "Shopify", account, "a-3", "Product");
        await SeedMappingAsync(otherConnection, "Shopify", otherAccount, "b-1", "ProductVariant");

        // Act
        PagedResponse<MappingResponse> byConnection = await GetPageAsync<MappingResponse>(
            owner, $"/mappings?connectionId={connectionId}");
        PagedResponse<MappingResponse> byOwnerType = await GetPageAsync<MappingResponse>(
            owner, $"/mappings?connectionId={connectionId}&ownerType=Product");
        PagedResponse<MappingResponse> byAccount = await GetPageAsync<MappingResponse>(
            owner, $"/mappings?platform=Shopify&account={otherAccount}");
        PagedResponse<MappingResponse> secondPage = await GetPageAsync<MappingResponse>(
            owner, $"/mappings?connectionId={connectionId}&page=2&pageSize=2");

        // Assert
        Assert.Equal(3, byConnection.TotalCount);
        Assert.Equal(["a-1", "a-2", "a-3"], byConnection.Items.Select(mapping => mapping.ExternalId));
        MappingResponse product = Assert.Single(byOwnerType.Items);
        Assert.Equal("a-3", product.ExternalId);
        Assert.Equal(otherConnection, Assert.Single(byAccount.Items).ConnectionId);
        Assert.Equal(["a-3"], secondPage.Items.Select(mapping => mapping.ExternalId));
        Assert.Equal(3, secondPage.TotalCount);
    }

    [Fact]
    public async Task ListMappings_ExactTriple_ReturnsTheSingleMappingAndEmptyWhenAbsentAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        (Guid connectionId, string account) = await SeedConnectionWithAccountAsync("Shopify");
        await SeedMappingAsync(connectionId, "Shopify", account, "gid://exact", "ProductVariant");

        PagedResponse<MappingResponse> found = await GetPageAsync<MappingResponse>(
            owner, $"/mappings?platform=Shopify&account={account}&externalId={Uri.EscapeDataString("gid://exact")}");
        PagedResponse<MappingResponse> absent = await GetPageAsync<MappingResponse>(
            owner, $"/mappings?platform=Shopify&account={account}&externalId=missing");

        Assert.Equal("gid://exact", Assert.Single(found.Items).ExternalId);
        Assert.Empty(absent.Items);
        Assert.Equal(0, absent.TotalCount);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    public async Task ConnectionTransition_UnknownConnection_Returns404NotFoundCodeAsync(string action)
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await PostAsync(
            owner, $"{IntegrationsRoot}/connections/{Guid.NewGuid()}/{action}");

        await AssertNotFoundProblemAsync(response);
    }

    [Theory]
    [InlineData("retry")]
    [InlineData("reconcile")]
    public async Task ExceptionAction_UnknownException_Returns404NotFoundCodeAsync(string action)
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);

        using HttpResponseMessage response = await PostAsync(
            owner, $"{IntegrationsRoot}/exceptions/{Guid.NewGuid()}/{action}");

        await AssertNotFoundProblemAsync(response);
    }

    [Fact]
    public async Task ConnectionTransition_KnownConnection_PausesThenResumesAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid connectionId = await SeedConnectionAsync("Shopify");

        using HttpResponseMessage paused = await PostAsync(owner, $"{IntegrationsRoot}/connections/{connectionId}/pause");
        bool pausedState = await ReadIsPausedAsync(connectionId);
        using HttpResponseMessage resumed = await PostAsync(owner, $"{IntegrationsRoot}/connections/{connectionId}/resume");
        bool resumedState = await ReadIsPausedAsync(connectionId);

        Assert.Equal(HttpStatusCode.NoContent, paused.StatusCode);
        Assert.True(pausedState);
        Assert.Equal(HttpStatusCode.NoContent, resumed.StatusCode);
        Assert.False(resumedState);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    public async Task ConnectionTransition_AsStaff_IsForbiddenAsync(string action)
    {
        Guid connectionId = await SeedConnectionAsync("Shopify");
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            "Staff!Password#2025x");

        using HttpResponseMessage response = await PostAsync(staff, $"{IntegrationsRoot}/connections/{connectionId}/{action}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    public async Task ConnectionTransition_Anonymous_IsUnauthorizedAsync(string action)
    {
        using HttpClient anonymous = _factory.CreateApiClient();

        using HttpResponseMessage response = await anonymous.PostAsync(
            $"{IntegrationsRoot}/connections/{Guid.NewGuid()}/{action}", content: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task<PagedResponse<T>> GetPageAsync<T>(HttpClient client, string path)
    {
        using HttpResponseMessage response = await client.GetAsync(IntegrationsRoot + path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        PagedResponse<T>? page = await response.Content.ReadFromJsonAsync<PagedResponse<T>>(AcceptanceApiSession.Json);
        return page ?? throw new InvalidOperationException("The response carried no page.");
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string uri)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, uri);
        request.Headers.Add(CsrfHeaderName, await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }

    private static async Task AssertNotFoundProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("NotFound", document.RootElement.GetProperty("errorCode").GetString());
    }

    private async Task<bool> ReadIsPausedAsync(Guid connectionId)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        return await context.IntegrationConnections.AsNoTracking()
            .Where(connection => connection.Id == connectionId)
            .Select(connection => connection.IsPaused)
            .SingleAsync();
    }

    private async Task<Guid> SeedConnectionAsync(string platform)
    {
        (Guid id, _) = await SeedConnectionWithAccountAsync(platform);
        return id;
    }

    private async Task<(Guid Id, string Account)> SeedConnectionWithAccountAsync(string platform)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        IntegrationConnection connection = new()
        {
            Id = Guid.NewGuid(),
            Platform = platform,
            Account = $"acct-{Guid.NewGuid():N}",
            Scopes = "read",
            ApiVersion = "v1",
            EnabledCapabilities = "orders",
            CredentialReference = "vault://test/secret",
        };
        context.IntegrationConnections.Add(connection);
        await context.SaveChangesAsync();
        return (connection.Id, connection.Account);
    }

    private async Task<List<Guid>> SeedRunsAsync(Guid connectionId, DateTimeOffset firstStart, int count)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        List<Guid> ids = [];
        for (int index = 0; index < count; index++)
        {
            DateTimeOffset startedAt = firstStart.AddMinutes(index);
            Guid id = Guid.NewGuid();
            ids.Add(id);
            context.SyncRuns.Add(new SyncRun
            {
                Id = id,
                ConnectionId = connectionId,
                Resource = "orders",
                StartedAtUtc = startedAt,
                CreatedAtUtc = startedAt,
                UpdatedAtUtc = startedAt,
            });
        }

        await context.SaveChangesAsync();
        return ids;
    }

    private async Task SeedMappingAsync(
        Guid connectionId,
        string platform,
        string account,
        string externalId,
        string ownerType)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        context.EntityMappings.Add(new EntityMapping
        {
            Id = Guid.NewGuid(),
            ConnectionId = connectionId,
            Platform = platform,
            Account = account,
            ExternalId = externalId,
            OwnerType = ownerType,
            InternalId = Guid.NewGuid(),
        });
        await context.SaveChangesAsync();
    }
}
