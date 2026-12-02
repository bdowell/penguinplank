using System.Text;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;
using UnitTests.Catalog.UseCases;

namespace UnitTests.CatalogImport;

public class ImportPreviewReviewUseCaseTests
{
    private static readonly DateTimeOffset s_now = new(2025, 3, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_previewId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    // The reader stores the quoted ETag ("AAAA="); the API passes the If-Match value with its quotes removed.
    private static readonly string s_storedETag = ETag.Encode([0, 0, 0, 0, 0, 0, 0, 9]);

    private static readonly string s_ifMatch = s_storedETag.Trim('"');

    private static readonly string s_otherIfMatch = ETag.Encode([0, 0, 0, 0, 0, 0, 0, 8]).Trim('"');

    private static readonly string s_csv =
        "Handle,Title,Type,Option1 Name,Option1 Value,Variant SKU,Variant Price\r\n"
        + "mug,Mug,Mug,Title,Default Title,SKU-1,10.00\r\n"
        + "plate,Plate,Plate,Title,Default Title,SKU-2,5.00\r\n"
        + "bowl,Bowl,Bowl,Title,Default Title,,5.00\r\n";

    [Fact]
    public async Task GetExecuteAsync_ActivePreview_ReturnsSummaryWithTypeTableAndCountsAsync()
    {
        // Arrange
        Harness harness = new();

        // Act
        Result<ImportPreviewSummary> result = await harness.Get.ExecuteAsync(s_previewId, Owner(), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(s_previewId, result.Value.Preview.PreviewId);
        Assert.Equal(2, result.Value.OutcomeCounts[ImportRowOutcome.Create]);
        Assert.Equal(1, result.Value.OutcomeCounts[ImportRowOutcome.Error]);
        Assert.Equal(2, result.Value.TypeTable.Count);
    }

    [Fact]
    public async Task ExecuteAsync_ExpiredPreview_AllReadUseCasesReturnPreviewNotFoundAsync()
    {
        // Arrange
        Harness harness = new();
        harness.Clock.SetUtcNow(s_now.AddHours(25));
        ActorContext actor = Owner();

        // Act
        Result<ImportPreviewSummary> summary = await harness.Get.ExecuteAsync(s_previewId, actor, CancellationToken.None);
        Result<ImportPreviewRowsPage> rows = await harness.List.ExecuteAsync(
            new ListImportPreviewRowsRequest(s_previewId, null, null, 1, null), actor, CancellationToken.None);
        Result<string> report = await harness.Report.ExecuteAsync(s_previewId, actor, CancellationToken.None);

        // Assert
        Assert.Equal(ErrorCode.ImportPreviewNotFound, summary.Error.Code);
        Assert.Equal(ErrorCode.ImportPreviewNotFound, rows.Error.Code);
        Assert.Equal(ErrorCode.ImportPreviewNotFound, report.Error.Code);
    }

    [Fact]
    public async Task ListExecuteAsync_PageSizeAndOutcomeFilter_ReturnsPagedRowsWithTotalAsync()
    {
        // Arrange
        Harness harness = new();

        // Act
        Result<ImportPreviewRowsPage> all = await harness.List.ExecuteAsync(
            new ListImportPreviewRowsRequest(s_previewId, null, null, 2, 2), Owner(), CancellationToken.None);
        Result<ImportPreviewRowsPage> errors = await harness.List.ExecuteAsync(
            new ListImportPreviewRowsRequest(s_previewId, ImportRowOutcome.Error, null, 1, 500), Owner(), CancellationToken.None);

        // Assert
        Assert.Equal(3, all.Value.TotalCount);
        Assert.Equal([3], all.Value.Items.Select(row => row.RecordNumber));
        Assert.Equal(1, errors.Value.TotalCount);
        Assert.Equal(200, errors.Value.PageSize);
    }

    [Fact]
    public async Task ReportExecuteAsync_PreviewWithError_ReturnsCsvWithHeaderAndErrorRowAsync()
    {
        // Arrange
        Harness harness = new();

        // Act
        Result<string> result = await harness.Report.ExecuteAsync(s_previewId, Owner(), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Contains(ImportMessageCodes.SkuRequired, result.Value);
    }

    [Fact]
    public async Task UpdateExecuteAsync_ValidDecisions_RecomputesPlanAndSavesUnderVersionAsync()
    {
        // Arrange
        Harness harness = new();
        ImportDecisions decisions = Decisions(new Dictionary<string, TrackingMode> { ["mug"] = TrackingMode.Quantity });

        // Act
        Result<ImportPreviewSummary> result = await harness.Update.ExecuteAsync(
            new UpdateImportDecisionsRequest(s_previewId, decisions, s_ifMatch, "key-1"), Owner(), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(s_ifMatch, harness.Store.SavedExpectedVersion);
        Assert.Equal(TrackingMode.Quantity, harness.Store.Decisions.TypeTracking["mug"]);
        Assert.Equal(2, harness.Store.Plan.OutcomeCounts[ImportRowOutcome.Create]);
    }

    [Fact]
    public async Task UpdateExecuteAsync_QuotedOrUnquotedCurrentVersion_IsAcceptedAsync()
    {
        // Regression: the stored token is quoted and the If-Match value arrives unquoted, so a text comparison
        // rejected every decision edit as stale.
        foreach (string version in new[] { s_ifMatch, s_storedETag })
        {
            Harness harness = new();

            Result<ImportPreviewSummary> result = await harness.Update.ExecuteAsync(
                new UpdateImportDecisionsRequest(s_previewId, Decisions(new Dictionary<string, TrackingMode> { ["mug"] = TrackingMode.Serialized }), version, "key-1"),
                Owner(),
                CancellationToken.None);

            Assert.True(result.IsSuccess, $"Version '{version}' was refused.");
        }
    }
    [Fact]
    public async Task UpdateExecuteAsync_StaleVersion_ReturnsStaleVersionAndSavesNothingAsync()
    {
        // Arrange
        Harness harness = new();

        // Act
        Result<ImportPreviewSummary> result = await harness.Update.ExecuteAsync(
            new UpdateImportDecisionsRequest(s_previewId, Decisions(new Dictionary<string, TrackingMode>()), s_otherIfMatch, "key-1"), Owner(), CancellationToken.None);

        // Assert
        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Null(harness.Store.SavedExpectedVersion);
    }

    [Fact]
    public async Task UpdateExecuteAsync_RecordOutsideFile_ReturnsValidationAsync()
    {
        // Arrange
        Harness harness = new();
        ImportDecisions decisions = Decisions(new Dictionary<string, TrackingMode>()) with { AcceptedSuggestions = new HashSet<int> { 99 } };

        // Act
        Result<ImportPreviewSummary> result = await harness.Update.ExecuteAsync(
            new UpdateImportDecisionsRequest(s_previewId, decisions, s_ifMatch, "key-1"), Owner(), CancellationToken.None);

        // Assert
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Null(harness.Store.SavedExpectedVersion);
    }

    private static ImportDecisions Decisions(IReadOnlyDictionary<string, TrackingMode> tracking)
    {
        return new ImportDecisions(false, tracking, new HashSet<int>(), new HashSet<int>(), new Dictionary<int, bool>());
    }

    private static ActorContext Owner() => new(Guid.NewGuid(), Role.Owner);

    private sealed class Harness
    {
        public Harness()
        {
            Clock = new MutableTimeProvider(s_now);
            Store = new FakeStore(BuildStored());
            var pipeline = new IdempotencyPipeline(new InMemoryIdempotencyStore());
            Get = new GetImportPreviewUseCase(Store, Clock);
            List = new ListImportPreviewRowsUseCase(Store, Clock);
            Report = new BuildImportReportUseCase(Store, Clock);
            Update = new UpdateImportDecisionsUseCase(Store, new FakeFactsReader(), new FakeRunStore(), pipeline, Clock);
        }

        public MutableTimeProvider Clock { get; }

        public FakeStore Store { get; }

        public GetImportPreviewUseCase Get { get; }

        public ListImportPreviewRowsUseCase List { get; }

        public BuildImportReportUseCase Report { get; }

        public UpdateImportDecisionsUseCase Update { get; }

        private static StoredParts BuildStored()
        {
            CsvParseResult parsed = CsvParser.Parse(
                CsvDecoder.Decode(Encoding.UTF8.GetBytes(s_csv)).Value,
                new CsvLimits(CsvLimits.DefaultMaxFileBytes, CsvLimits.DefaultMaxRecords, CsvLimits.DefaultMaxColumns, CsvLimits.DefaultMaxFieldLength),
                ShopifyColumns.IsRetained).Value;
            var options = new ImportOptions("Shopify", "shop.example", "each");
            ImportDecisions decisions = Decisions(new Dictionary<string, TrackingMode>());
            ImportCandidates candidates = ImportCandidateMapper.Map(ShopifyRecordReader.Read(parsed), parsed, options, false);
            ImportPlan plan = ImportPlanner.Plan(candidates, new ImportCatalogFacts([], [], [], []), options, decisions);
            return new StoredParts(ImportContent.FromParseResult(parsed), plan, decisions);
        }
    }

    private sealed record StoredParts(ImportContent Content, ImportPlan Plan, ImportDecisions Decisions);

    private sealed class FakeStore : IImportPreviewStore
    {
        private readonly ImportContent _content;

        public FakeStore(StoredParts parts)
        {
            _content = parts.Content;
            Plan = parts.Plan;
            Decisions = parts.Decisions;
        }

        public ImportPlan Plan { get; private set; }

        public ImportDecisions Decisions { get; private set; }

        public string? SavedExpectedVersion { get; private set; }

        public Task<StoredImportPreview?> GetAsync(Guid previewId, CancellationToken cancellationToken)
        {
            return Task.FromResult<StoredImportPreview?>(previewId != s_previewId ? null : new StoredImportPreview(
                s_previewId, Guid.NewGuid(), "Shopify", "shop.example", Guid.NewGuid(), "products.csv", "abc", 100, 3, 7, "each",
                Decisions, Plan.OutcomeCounts, ImportPreviewStatus.Active, s_now, s_now.AddHours(24), s_storedETag));
        }

        public Task<ImportContent?> GetContentAsync(Guid previewId, CancellationToken cancellationToken) => Task.FromResult<ImportContent?>(_content);

        public Task<ImportPlan?> GetPlanAsync(Guid previewId, CancellationToken cancellationToken) => Task.FromResult<ImportPlan?>(Plan);

        public Task<Result> SaveDecisionsAsync(
            Guid previewId, string expectedVersion, ImportDecisions decisions, ImportPlan plan, CancellationToken cancellationToken)
        {
            SavedExpectedVersion = expectedVersion;
            Decisions = decisions;
            Plan = plan;
            return Task.FromResult(Result.Success());
        }

        public Task<Guid> SaveAsync(NewImportPreview preview, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> TryClaimForApplyAsync(Guid previewId, DateTimeOffset nowUtc, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MarkAppliedAsync(Guid previewId, Guid runId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> PurgeExpiredAsync(DateTimeOffset nowUtc, int batchSize, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeFactsReader : IImportCatalogFactsReader
    {
        public Task<ImportCatalogFacts> LoadAsync(string platform, string account, CancellationToken cancellationToken)
            => Task.FromResult(new ImportCatalogFacts([], [], [], []));
    }

    private sealed class FakeRunStore : IImportRunStore
    {
        public Task<DateTimeOffset?> FindLastAppliedAsync(Guid connectionId, string fileSha256, CancellationToken cancellationToken)
            => Task.FromResult<DateTimeOffset?>(null);

        public Task AddAsync(NewImportRun run, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ImportRunRecord?> GetAsync(Guid runId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ImportRunRecord?> FindByPreviewAsync(Guid previewId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ImportRunRecord?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<string, (PayloadHash Hash, ResultRef? Result)> _records = new(StringComparer.Ordinal);

        public Task<IdempotencyOutcome> BeginAsync(
            IdempotencyKey key, Caller caller, Operation operation, PayloadHash payloadHash, CancellationToken cancellationToken)
        {
            if (_records.TryGetValue(key.Value, out (PayloadHash Hash, ResultRef? Result) existing))
            {
                return Task.FromResult(IdempotencyDecision.ForExisting(existing.Hash, payloadHash, existing.Result));
            }

            _records[key.Value] = (payloadHash, null);
            return Task.FromResult(IdempotencyOutcome.New);
        }

        public Task CompleteAsync(IdempotencyKey key, ResultRef result, CancellationToken cancellationToken)
        {
            _records[key.Value] = (_records[key.Value].Hash, result);
            return Task.CompletedTask;
        }
    }
}
