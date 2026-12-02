using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Integrations;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Placeholders;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

public sealed class IntegrationConnectionsComponentTests : IDisposable
{
    private readonly BunitContext _context = new();
    private readonly FakeConnections _api = new();

    public IntegrationConnectionsComponentTests()
    {
        _context.Services.AddSingleton<IIntegrationConnectionsApiClient>(_api);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Connections_ExistingConnections_ShowsDetailsAndCredentialStatus()
    {
        _api.Connections.Add(Connection());

        IRenderedComponent<IntegrationConnections> page = _context.Render<IntegrationConnections>();

        Assert.Contains("demo.myshopify.com", page.Find("table").TextContent, StringComparison.Ordinal);
        Assert.Contains("Not configured", page.Find("table").TextContent, StringComparison.Ordinal);
        Assert.Contains("read_products", page.Find("table").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_RequiredFieldsMissing_ShowsErrorsAndDoesNotSubmit()
    {
        IRenderedComponent<IntegrationConnections> page = _context.Render<IntegrationConnections>();

        page.Find("form").Submit();

        Assert.Contains("Platform is required.", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Account is required.", page.Markup, StringComparison.Ordinal);
        Assert.Empty(_api.Creates);
    }

    [Fact]
    public void Create_ValidDetails_RefreshesListAndExplainsCredentialSetup()
    {
        IRenderedComponent<IntegrationConnections> page = _context.Render<IntegrationConnections>();
        Fill(page);

        page.Find("form").Submit();

        Assert.Equal("demo.myshopify.com", Assert.Single(_api.Creates).Contract.Account);
        Assert.Contains("demo.myshopify.com", page.Find("table").TextContent, StringComparison.Ordinal);
        Assert.Contains("Configure credentials separately", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_UnknownOutcome_RetryReusesIdempotencyKey()
    {
        _api.Results.Enqueue(ApiResult.Failure<CreatedResource>(new ApiError(
            ApiErrorKind.Connectivity, null, null, "Offline", null, null)));
        IRenderedComponent<IntegrationConnections> page = _context.Render<IntegrationConnections>();
        Fill(page);

        page.Find("form").Submit();
        Assert.Contains("result is unknown", page.Markup, StringComparison.Ordinal);
        page.Find("form").Submit();

        Assert.Equal(["key-1", "key-1"], _api.Creates.Select(call => call.Key));
    }

    [Fact]
    public void Load_Failure_OffersRetry()
    {
        _api.FailLoad = true;
        IRenderedComponent<IntegrationConnections> page = _context.Render<IntegrationConnections>();
        Assert.Contains("Could not reach the server", page.Markup, StringComparison.Ordinal);

        _api.FailLoad = false;
        page.Find("button").Click();

        Assert.Contains("No integrations yet.", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Integrations_Staff_DoesNotLoadConnectionsOrShowFormAsync()
    {
        var session = new AuthSession(new StaffAuth());
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);

        IRenderedComponent<Integrations> page = _context.Render<Integrations>();

        Assert.Contains("Owner access required", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("form"));
        Assert.Equal(0, _api.Loads);
    }

    private static void Fill(IRenderedComponent<IntegrationConnections> page)
    {
        page.Find("#integration-platform").Input("Shopify");
        page.Find("#integration-account").Input("demo.myshopify.com");
        page.Find("#integration-version").Input("2026-10");
        page.Find("#integration-scopes").Input("read_products");
        page.Find("#integration-capabilities").Input("catalog");
        page.Find("#integration-direction").Change("Inbound");
    }

    private static ConnectionResponse Connection() => new()
    {
        Id = Guid.NewGuid(),
        Platform = "Shopify",
        Account = "demo.myshopify.com",
        ApiVersion = "2026-10",
        Scopes = "read_products",
        EnabledCapabilities = "catalog",
        SyncDirection = "Inbound",
        Health = "Unknown",
        Enabled = false,
        HasCredential = false,
        CredentialState = "Active",
    };

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;
        public string NewKey() => $"key-{++_next}";
    }

    private sealed class FakeConnections : IIntegrationConnectionsApiClient
    {
        public List<ConnectionResponse> Connections { get; } = [];
        public List<(RegisterConnectionContract Contract, string? Key)> Creates { get; } = [];
        public Queue<ApiResult<CreatedResource>> Results { get; } = [];
        public bool FailLoad { get; set; }
        public int Loads { get; private set; }

        public Task<ApiResult<IReadOnlyList<ConnectionResponse>>> ListConnectionsAsync(CancellationToken cancellationToken = default)
        {
            Loads++;
            return Task.FromResult(FailLoad
                ? ApiResult.Failure<IReadOnlyList<ConnectionResponse>>(new ApiError(ApiErrorKind.Connectivity, null, null, "Offline", null, null))
                : ApiResult.Success<IReadOnlyList<ConnectionResponse>>(Connections.ToArray()));
        }

        public Task<ApiResult<CreatedResource>> CreateConnectionAsync(
            RegisterConnectionContract connection,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default)
        {
            Creates.Add((connection, idempotencyKey));
            ApiResult<CreatedResource> result = Results.Count > 0
                ? Results.Dequeue()
                : ApiResult.Success(new CreatedResource { Id = Guid.NewGuid() });
            if (result.IsSuccess)
            {
                Connections.Add(Connection());
            }

            return Task.FromResult(result);
        }
    }

    private sealed class StaffAuth : IAuthApiClient
    {
        public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "staff@example.test", Role = "Staff" }));

        public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
