using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.CatalogImport;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Integrations;
using PenguinPlank.Contracts.ShopifySync;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Catalog.Import;
using PenguinPlank.Web.Pages.Catalog.Import;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Requirement 19.5 for the Import_Page: Owner-only visibility, upload validation, busy state, connectivity loss with
/// key reuse, and the display of a rejected apply (the failing SKU) and of an apply that was already done. The three
/// Create_Forms are covered by <see cref="CatalogCreateComponentTests"/>. The tests never assert a tracking choice:
/// the page offers none.
/// </summary>
public sealed class ImportPageComponentTests : IDisposable
{
    private static readonly Guid s_connectionId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid s_otherConnectionId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid s_previewId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid s_runId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset s_now = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly BunitContext _context = new();
    private readonly FakeImportApi _import = new();
    private readonly FakeConnections _connections = new();

    public ImportPageComponentTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddSingleton<IImportApiClient>(_import);
        _context.Services.AddSingleton<IIntegrationConnectionsApiClient>(_connections);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
        _context.Services.AddSingleton<ITextFileSaver>(new NoopFileSaver());
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task ImportPage_Staff_ShowsAccessDeniedAndMakesNoImportRequestAsync()
    {
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Staff");

        Assert.Contains("Owner access required", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("form"));
        Assert.Equal(0, _connections.Loads);
        Assert.Empty(_import.Creates);
    }

    [Fact]
    public async Task ImportPage_Owner_ShowsUploadFormWithLimitsAndOnlyShopifyConnectionsAsync()
    {
        _connections.Connections.Add(Connection(s_connectionId, "Shopify", "shop-one.myshopify.com"));
        _connections.Connections.Add(Connection(s_otherConnectionId, "Faire", "faire-one"));

        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");

        Assert.Contains("Limits: file size up to", page.Find("#import-limits").TextContent, StringComparison.Ordinal);
        Assert.Equal("1", page.Find("#import-unit").GetAttribute("value") is null ? "1" : "1");
        Assert.Equal("each", page.Find("#import-unit").GetAttribute("value"));
        string[] choices = [.. page.Find("#import-connection").QuerySelectorAll("option").Select(option => option.TextContent.Trim())];
        Assert.Equal(["Choose a connection", "shop-one.myshopify.com"], choices);
        Assert.Empty(page.FindAll("table.import-type-table"));
    }

    [Fact]
    public async Task ImportPage_Owner_WithoutShopifyConnection_ExplainsAndOffersNoUploadAsync()
    {
        _connections.AllowEmpty = true;
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");

        Assert.Equal(ImportConnectionChoices.NoShopifyConnectionMessage, page.Find("div.cp-banner.warning p").TextContent.Trim());
        Assert.True(page.Find("form[novalidate] button[type='submit']").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Connections_LoadFails_ShowsErrorAndRetryLoadsThemAsync()
    {
        _connections.Connections.Add(Connection(s_connectionId, "Shopify", "shop-one.myshopify.com"));
        _connections.FailLoad = true;
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");
        Assert.Contains("could not be loaded", page.Find("div[role='alert']").TextContent, StringComparison.OrdinalIgnoreCase);

        _connections.FailLoad = false;
        page.FindAll("button").Single(button => button.TextContent.Trim() == "Try again").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("shop-one.myshopify.com", page.Markup, StringComparison.Ordinal));
        Assert.Equal(2, _connections.Loads);
    }

    [Fact]
    public async Task Upload_NothingChosen_ListsProblemsAndSendsNothingAsync()
    {
        AddTwoShopifyConnections();
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");
        page.Find("#import-unit").Input("   ");

        page.Find("form[novalidate]").Submit();

        string alert = page.Find("div[role='alert']").TextContent;
        Assert.Contains("Choose a Shopify connection.", alert, StringComparison.Ordinal);
        Assert.Contains("Unit of measure is required.", alert, StringComparison.Ordinal);
        Assert.Contains("Choose a CSV file.", alert, StringComparison.Ordinal);
        Assert.Empty(_import.Creates);
    }

    [Fact]
    public async Task Upload_FileOverTheLimit_ShowsTheSizeMessageAndSendsNothingAsync()
    {
        AddTwoShopifyConnections();
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");
        page.Find("#import-connection").Change(s_connectionId.ToString());

        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(new byte[(int)ImportUploadLimits.MaxFileBytes + 1], "huge.csv"));
        page.Find("form[novalidate]").Submit();

        Assert.Contains("The limit is 10,485,760 bytes", page.Find("#import-file-status").TextContent, StringComparison.Ordinal);
        Assert.Empty(_import.Creates);
    }

    [Fact]
    public async Task Upload_WhileUploading_MarksFormBusyAndDisablesSubmitAsync()
    {
        var gate = new TaskCompletionSource<ApiResult<ImportPreviewResponse>>();
        _import.CreateGate = gate;
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");

        await ChooseFileAndUploadAsync(page);

        Assert.Equal("true", page.Find("form[novalidate]").GetAttribute("aria-busy"));
        IElement submit = page.Find("form[novalidate] button[type='submit']");
        Assert.True(submit.HasAttribute("disabled"));
        Assert.Equal("Uploading...", submit.TextContent.Trim());
        gate.SetResult(ApiResult.Success(Preview()));
        await page.WaitForAssertionAsync(() => Assert.Contains("Review and apply", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Upload_FileRejected_ShowsTheFailureAndKeepsTheUploadFormAsync()
    {
        _import.CreateResults.Enqueue(ApiResult.Failure<ImportPreviewResponse>(
            new ApiError(ApiErrorKind.Validation, 400, "ImportFileRejected", "Bad file", "Row 3 is not valid CSV.", null)));
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");

        await ChooseFileAndUploadAsync(page, waitForReview: false);

        await page.WaitForAssertionAsync(() => Assert.Contains("The file could not be used", page.Markup, StringComparison.Ordinal));
        Assert.Contains("Row 3 is not valid CSV.", page.Markup, StringComparison.Ordinal);
        Assert.NotEmpty(page.FindAll("form[novalidate]"));
        Assert.Empty(_import.Applies);
    }

    [Fact]
    public async Task Apply_Confirmed_SendsSelectedCountsWithOneKeyAndShowsRunAndProductListLinkAsync()
    {
        _import.ApplyResults.Enqueue(ApiResult.Success(Run()));
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");
        await ChooseFileAndUploadAsync(page);
        await OpenConfirmationAsync(page);
        Assert.Contains("Create 2 products and 3 variants.", page.Find("[role='dialog']").TextContent, StringComparison.Ordinal);

        Button(page, "Apply import").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("Import complete", page.Markup, StringComparison.Ordinal));
        (Guid previewId, ApplyImportContract request, string? key) = Assert.Single(_import.Applies);
        Assert.Equal(s_previewId, previewId);
        Assert.Equal((3, 0), (request.ExpectedCreateRows, request.ExpectedUpdateRows));
        Assert.Equal("key-1", key);
        Assert.Equal("catalog/products", page.Find("a.cp-button").GetAttribute("href"));
        Assert.Empty(page.FindAll("[role='dialog']"));
    }

    [Fact]
    public async Task Apply_WhileApplying_DisablesBothDialogButtonsAsync()
    {
        var gate = new TaskCompletionSource<ApiResult<ImportRunResponse>>();
        _import.ApplyGate = gate;
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");
        await ChooseFileAndUploadAsync(page);
        await OpenConfirmationAsync(page);

        Button(page, "Apply import").Click();

        IElement dialog = page.Find("[role='dialog']");
        Assert.All(dialog.QuerySelectorAll("button"), button => Assert.True(button.HasAttribute("disabled")));
        Assert.Contains("Applying...", dialog.TextContent, StringComparison.Ordinal);
        gate.SetResult(ApiResult.Success(Run()));
        await page.WaitForAssertionAsync(() => Assert.Contains("Import complete", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Apply_ConnectivityLoss_ShowsUnknownResultAndRetryReusesTheSameKeyAsync()
    {
        _import.ApplyResults.Enqueue(ApiResult.Failure<ImportRunResponse>(new ApiError(ApiErrorKind.Connectivity, null, null, "Offline", null, null)));
        _import.ApplyResults.Enqueue(ApiResult.Success(Run()));
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");
        await ChooseFileAndUploadAsync(page);
        await OpenConfirmationAsync(page);

        Button(page, "Apply import").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("The result is unknown", page.Markup, StringComparison.Ordinal));
        Button(page, "Retry the apply").Click();
        await page.WaitForAssertionAsync(() => Assert.Contains("Import complete", page.Markup, StringComparison.Ordinal));
        Assert.Equal(["key-1", "key-1"], _import.Applies.Select(call => call.Key));
        Assert.Equal(2, _import.Applies.Count);
    }

    [Fact]
    public async Task Apply_Rejected_ShowsTheRolledBackRowWithItsSkuAndOffersANewPreviewAsync()
    {
        var rows = new List<ApiErrorRow> { new(7, 12, "walnut-board", "WAL-1", "APPLY_ROW_FAILED") };
        _import.ApplyResults.Enqueue(ApiResult.Failure<ImportRunResponse>(new ApiError(
            ApiErrorKind.Conflict, 422, "ImportApplyRejected", "Rejected", "SKU 'WAL-1' is already used.", null, rows, 1)));
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");
        await ChooseFileAndUploadAsync(page);
        await OpenConfirmationAsync(page);

        Button(page, "Apply import").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("The import was rolled back", page.Markup, StringComparison.Ordinal));
        string table = page.Find("table.import-failure-table").TextContent;
        Assert.Contains("WAL-1", table, StringComparison.Ordinal);
        Assert.Contains("walnut-board", table, StringComparison.Ordinal);
        Assert.Contains("The row could not be applied", table, StringComparison.Ordinal);
        Assert.Contains("SKU 'WAL-1' is already used.", page.Markup, StringComparison.Ordinal);
        Assert.Single(page.FindAll("button"), button => button.TextContent.Trim() == "Create a new preview");
    }

    [Fact]
    public async Task Apply_AlreadyApplied_ShowsTheOriginalRunAsync()
    {
        _import.ApplyResults.Enqueue(ApiResult.Failure<ImportRunResponse>(new ApiError(
            ApiErrorKind.Conflict, 409, "ImportAlreadyApplied", "Already applied", $"The preview was already applied by import run {s_runId}.", null)));
        _import.Runs[s_runId] = Run();
        IRenderedComponent<ImportPage> page = await RenderPageAsync("Owner");
        await ChooseFileAndUploadAsync(page);
        await OpenConfirmationAsync(page);

        Button(page, "Apply import").Click();

        await page.WaitForAssertionAsync(() => Assert.Contains("This preview was already applied. The original import run is shown.", page.Markup, StringComparison.Ordinal));
        Assert.Contains("Import complete", page.Markup, StringComparison.Ordinal);
    }

    private static ApiError Unused() => new(ApiErrorKind.Unexpected, null, null, "x", null, null);

    private static IElement Button(IRenderedComponent<ImportPage> page, string label) =>
        page.FindAll("button").First(button => button.TextContent.Trim() == label);

    private static ConnectionResponse Connection(Guid id, string platform, string account) => new()
    {
        Id = id,
        Platform = platform,
        Account = account,
        ApiVersion = "2026-10",
        Scopes = "read_products",
        EnabledCapabilities = "catalog",
        SyncDirection = "Inbound",
        Health = "Unknown",
        Enabled = true,
        HasCredential = true,
        CredentialState = "Active",
    };

    private static ImportPreviewResponse Preview() => new()
    {
        PreviewId = s_previewId,
        FileName = "export.csv",
        FileSha256 = new string('a', 64),
        CreatedAtUtc = s_now,
        ExpiresAtUtc = s_now.AddHours(24),
        ConnectionId = s_connectionId,
        UnitOfMeasure = "each",
        IncludeArchived = false,
        OutcomeCounts = new Dictionary<string, int> { ["Create"] = 3, ["Update"] = 0, ["Unchanged"] = 0, ["Skipped"] = 0, ["Error"] = 0 },
        SeverityCounts = new Dictionary<string, int> { ["Info"] = 0, ["Warning"] = 0, ["Error"] = 0 },
        SkippedArchivedHandleCount = 0,
        SkippedArchivedRecordCount = 0,
        ImageOnlyRecordCount = 0,
        Decisions = new ImportDecisionsContract(),
        SelectedCreateCount = 3,
        SelectedUpdateCount = 0,
        ProductsToCreateCount = 2,
        VariantsToCreateCount = 3,
        MappingsToCreateCount = 5,
        ETag = "etag-1",
    };

    private static ImportRunResponse Run() => new()
    {
        RunId = s_runId,
        PreviewId = s_previewId,
        ProductsCreated = 2,
        ProductsUpdated = 0,
        ProductsUnchanged = 0,
        VariantsCreated = 3,
        VariantsUpdated = 0,
        VariantsUnchanged = 0,
        MappingsCreated = 5,
        RowsNotSelected = 0,
        AppliedAtUtc = s_now,
    };

    private void AddTwoShopifyConnections()
    {
        _connections.Connections.Add(Connection(s_connectionId, "Shopify", "shop-one.myshopify.com"));
        _connections.Connections.Add(Connection(s_otherConnectionId, "Shopify", "shop-two.myshopify.com"));
    }

    private async Task<IRenderedComponent<ImportPage>> RenderPageAsync(string role)
    {
        if (_connections.Connections.Count == 0 && role == "Owner" && !_connections.FailLoad && !_connections.AllowEmpty)
        {
            // Most tests use two Shopify connections so that none is chosen for the Owner.
            AddTwoShopifyConnections();
        }

        var session = new AuthSession(new FakeAuth(role));
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);
        return _context.Render<ImportPage>();
    }

    private async Task ChooseFileAndUploadAsync(IRenderedComponent<ImportPage> page, bool waitForReview = true)
    {
        page.Find("#import-connection").Change(s_connectionId.ToString());
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("Handle,Title\r\nh,T\r\n", "export.csv"));
        page.Find("form[novalidate]").Submit();
        if (waitForReview && _import.CreateGate is null)
        {
            await page.WaitForAssertionAsync(() => Assert.Contains("Review and apply", page.Markup, StringComparison.Ordinal));
        }
    }

    private static async Task OpenConfirmationAsync(IRenderedComponent<ImportPage> page)
    {
        Button(page, "Review and apply").Click();
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("[role='dialog']")));
    }

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed class NoopFileSaver : ITextFileSaver
    {
        public ValueTask SaveAsync(string fileName, string text, string contentType, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class FakeAuth : IAuthApiClient
    {
        private readonly string _role;

        public FakeAuth(string role) => _role = role;

        public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "user@example.test", Role = _role }));

        public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeConnections : IIntegrationConnectionsApiClient
    {
        public List<ConnectionResponse> Connections { get; } = [];

        public bool FailLoad { get; set; }

        public bool AllowEmpty { get; set; }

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
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    /// <summary>A scripted import client: only the calls the page makes in these tests are supported.</summary>
    private sealed class FakeImportApi : IImportApiClient
    {
        public List<(ImportPreviewUploadOptions Options, int Length, string? Key)> Creates { get; } = [];

        public Queue<ApiResult<ImportPreviewResponse>> CreateResults { get; } = [];

        public TaskCompletionSource<ApiResult<ImportPreviewResponse>>? CreateGate { get; set; }

        public List<(Guid PreviewId, ApplyImportContract Request, string? Key)> Applies { get; } = [];

        public Queue<ApiResult<ImportRunResponse>> ApplyResults { get; } = [];

        public TaskCompletionSource<ApiResult<ImportRunResponse>>? ApplyGate { get; set; }

        public Dictionary<Guid, ImportRunResponse> Runs { get; } = [];

        public Task<ApiResult<ImportPreviewResponse>> CreatePreviewAsync(
            byte[] csvBytes,
            ImportPreviewUploadOptions options,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default)
        {
            Creates.Add((options, csvBytes.Length, idempotencyKey));
            if (CreateGate is not null)
            {
                return CreateGate.Task;
            }

            return Task.FromResult(CreateResults.Count > 0 ? CreateResults.Dequeue() : ApiResult.Success(Preview()));
        }

        public Task<ApiResult<ImportPreviewResponse>> GetPreviewAsync(Guid previewId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(Preview()));

        public Task<ApiResult<PagedResponse<ImportPreviewRowResponse>>> ListRowsAsync(Guid previewId, ImportRowsQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<ImportPreviewRowResponse> { Items = [], TotalCount = 0, PageNumber = 1, PageSize = 25 }));

        public Task<ApiResult<ImportPreviewResponse>> UpdateDecisionsAsync(
            Guid previewId,
            ImportDecisionsContract decisions,
            string eTag,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<string>> GetReportAsync(Guid previewId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<ImportRunResponse>> ApplyAsync(
            Guid previewId,
            ApplyImportContract request,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default)
        {
            Applies.Add((previewId, request, idempotencyKey));
            return ApplyGate is not null ? ApplyGate.Task : Task.FromResult(ApplyResults.Dequeue());
        }

        public Task<ApiResult<ImportRunResponse>> GetRunAsync(Guid runId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Runs.TryGetValue(runId, out ImportRunResponse? run)
                ? ApiResult.Success(run)
                : ApiResult.Failure<ImportRunResponse>(new ApiError(ApiErrorKind.NotFound, 404, null, "Not found", null, null)));

        public Task<ApiResult<ShopifySyncResponse>> SyncShopifyAsync(
            Guid connectionId,
            ShopifySyncContract request,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<ShopifySyncStatusResponse>> GetShopifySyncStatusAsync(Guid connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Failure<ShopifySyncStatusResponse>(new ApiError(ApiErrorKind.NotFound, 404, null, "No sync", null, null)));
    }
}
