using System.Text;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Catalog;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;
using UnitTests.Catalog.UseCases;

namespace UnitTests.CatalogImport;

public class ApplyImportPreviewUseCaseTests
{
    private const string ApplyKey = "apply-key-1";

    private static readonly DateTimeOffset s_now = new(2025, 3, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_previewId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_connectionId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid s_runId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static readonly string s_csv =
        "Handle,Title,Type,Option1 Name,Option1 Value,Variant SKU,Variant Price\r\n"
        + "mug,Mug,Mug,Title,Default Title,SKU-1,10.00\r\n"
        + "plate,Plate,Plate,Title,Default Title,SKU-2,5.00\r\n";

    [Fact]
    public async Task ExecuteAsync_ConfirmedPreview_CreatesRecordsMappingsAndRunInOneTransactionAsync()
    {
        // Arrange
        Harness harness = new();
        ActorContext actor = new(Guid.NewGuid(), Role.Owner);

        // Act
        Result<ImportRunRecord> result = await harness.UseCase.ExecuteAsync(Request(), actor, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(s_runId, result.Value.RunId);
        Assert.Equal(2, result.Value.ProductsCreated);
        Assert.Equal(2, result.Value.VariantsCreated);
        Assert.Equal(4, result.Value.MappingsCreated);
        Assert.Equal(4, result.Value.ExternalRefsCreated);
        Assert.Equal(["commit"], harness.Events);
        Assert.Equal(s_runId, Assert.Single(harness.Previews.AppliedRunIds));
        Assert.Equal(s_runId, Assert.Single(harness.Runs.Added).RunId);
        Assert.Empty(harness.FailureAuditor.Failures);

        Assert.All(harness.Writer.Products, product => Assert.Null(product.InternalNotes));
        CreateVariantRequest mug = Assert.Single(harness.Writer.Variants, variant => variant.Sku == "SKU-1");
        Assert.Equal(TrackingMode.Quantity, mug.TrackingMode);
        Assert.Equal("each", mug.UnitOfMeasure);
        Assert.Equal(10.00m, mug.RetailPrice);
        Assert.Null(mug.Name);

        // The stored decision says Serialized for Plate, but every imported variant is tracked by quantity.
        CreateVariantRequest plate = Assert.Single(harness.Writer.Variants, variant => variant.Sku == "SKU-2");
        Assert.Equal(TrackingMode.Quantity, plate.TrackingMode);
        Assert.Equal(
            ["p:mug", "p:plate", "v:mug|default title||", "v:plate|default title||"],
            harness.Mappings.Requests.Select(request => request.ExternalId).Order(StringComparer.Ordinal));

        Assert.Single(harness.Audit.Entries, entry => entry.Action == "ImportRunCreated");
        List<AuditEntry> recordEntries = harness.Audit.Entries.Where(entry => entry.Action.EndsWith("ImportCreated", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, recordEntries.Count);
        Assert.All(recordEntries, entry => Assert.Contains("ImportRunId=" + s_runId.ToString("D"), entry.PermittedChangeSummary));
    }

    [Fact]
    public async Task ExecuteAsync_CatalogChangedSincePreview_RejectsAsStaleAndWritesNothingAsync()
    {
        // Arrange: SKU-1 now exists, so the previewed Create row is no longer a Create.
        Harness harness = new();
        harness.Facts.Facts = new ImportCatalogFacts(
            [new ExistingProductFact(Guid.NewGuid(), "Existing", null, null, false)],
            [new ExistingVariantFact(Guid.NewGuid(), Guid.NewGuid(), "SKU-1", null, null, false)],
            [],
            []);

        // Act
        Result<ImportRunRecord> result = await harness.UseCase.ExecuteAsync(
            Request(), new ActorContext(Guid.NewGuid(), Role.Owner), CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.ImportStalePreview, result.Error.Code);
        Assert.Contains("SKU-1", result.Error.Message);
        Assert.Empty(harness.Writer.Products);
        Assert.Empty(harness.Writer.Variants);
        Assert.Empty(harness.Runs.Added);
        Assert.Empty(harness.Previews.AppliedRunIds);
        Assert.Equal(["rollback", "failureAudit"], harness.Events);
        Assert.Equal(ErrorCode.ImportStalePreview, Assert.Single(harness.FailureAuditor.Failures).Code);
    }

    [Fact]
    public async Task ExecuteAsync_CatalogRejectsVariant_RollsBackThenRecordsFailureAuditAsync()
    {
        // Arrange
        Harness harness = new();
        harness.Writer.FailSku = "SKU-2";

        // Act
        Result<ImportRunRecord> result = await harness.UseCase.ExecuteAsync(
            Request(), new ActorContext(Guid.NewGuid(), Role.Owner), CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.ImportApplyRejected, result.Error.Code);
        Assert.Contains("SKU-2", result.Error.Message);
        Assert.Equal(["rollback", "failureAudit"], harness.Events);
        FailureRecord failure = Assert.Single(harness.FailureAuditor.Failures);
        Assert.Equal(s_previewId, failure.PreviewId);
        Assert.Equal(ErrorCode.ImportApplyRejected, failure.Code);
        Assert.Empty(harness.Runs.Added);
        Assert.Empty(harness.Previews.AppliedRunIds);
    }

    [Fact]
    public async Task ExecuteAsync_ClaimLostAndRunCommitted_RejectsNamingTheWinnerRunAndWritesNothingAsync()
    {
        // Arrange: the winner committed between this apply's header read and its claim.
        Harness harness = new();
        harness.Previews.ClaimResult = false;
        harness.Runs.ExistingRun = CommittedRun();

        // Act
        Result<ImportRunRecord> result = await harness.UseCase.ExecuteAsync(
            Request(), new ActorContext(Guid.NewGuid(), Role.Owner), CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.ImportAlreadyApplied, result.Error.Code);
        Assert.Equal("The preview was already applied by import run " + s_runId.ToString("D") + ".", result.Error.Message);
        AssertNothingWrittenAndFailureAudited(harness);
    }

    [Fact]
    public async Task ExecuteAsync_ClaimLostAndNoRunVisible_RejectsAsBeingAppliedAndWritesNothingAsync()
    {
        // Arrange: another apply holds the claim but has not committed its run yet.
        Harness harness = new();
        harness.Previews.ClaimResult = false;
        harness.Runs.ExistingRun = null;

        // Act
        Result<ImportRunRecord> result = await harness.UseCase.ExecuteAsync(
            Request(), new ActorContext(Guid.NewGuid(), Role.Owner), CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.ImportAlreadyApplied, result.Error.Code);
        Assert.Equal("The preview is already being applied.", result.Error.Message);
        AssertNothingWrittenAndFailureAudited(harness);
    }

    private static void AssertNothingWrittenAndFailureAudited(Harness harness)
    {
        Assert.Empty(harness.Writer.Products);
        Assert.Empty(harness.Writer.Variants);
        Assert.Empty(harness.Runs.Added);
        Assert.Empty(harness.Previews.AppliedRunIds);
        Assert.Empty(harness.Mappings.Requests);
        Assert.Equal(["rollback", "failureAudit"], harness.Events);
        Assert.Equal(ErrorCode.ImportAlreadyApplied, Assert.Single(harness.FailureAuditor.Failures).Code);
    }

    private static ImportRunRecord CommittedRun()
    {
        return new ImportRunRecord(
            s_runId,
            s_previewId,
            s_connectionId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "products.csv",
            new string('a', 64),
            "winner-key",
            ProductsCreated: 2,
            VariantsCreated: 2,
            ProductsUpdated: 0,
            VariantsUpdated: 0,
            RowsUnchanged: 0,
            RowsNotSelected: 0,
            MappingsCreated: 4,
            ExternalRefsCreated: 4,
            AppliedAtUtc: s_now);
    }

    private static ApplyImportPreviewRequest Request()
    {
        return new ApplyImportPreviewRequest(s_previewId, ApplyKey, ExpectedCreateRows: 2, ExpectedUpdateRows: 0);
    }

    private static (ImportContent Content, ImportPlan Plan, ImportDecisions Decisions) BuildStoredPreview()
    {
        var limits = new CatalogImportOptions().ToCsvLimits();
        var options = new ImportOptions("Shopify", "shop.example", "each");
        var decisions = new ImportDecisions(
            false,
            new Dictionary<string, TrackingMode> { ["mug"] = TrackingMode.Quantity, ["plate"] = TrackingMode.Serialized },
            new HashSet<int>(),
            new HashSet<int>(),
            new Dictionary<int, bool>());

        ImportFileResult<string> text = CsvDecoder.Decode(Encoding.UTF8.GetBytes(s_csv));
        ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(text.Value, limits, ShopifyColumns.IsRetained);
        ImportCandidates candidates = ImportCandidateMapper.Map(
            ShopifyRecordReader.Read(parsed.Value), parsed.Value, options, includeArchived: false);
        ImportPlan plan = ImportPlanner.Plan(candidates, new ImportCatalogFacts([], [], [], []), options, decisions);
        return (ImportContent.FromParseResult(parsed.Value), plan, decisions);
    }

    private sealed record FailureRecord(Guid PreviewId, string FileSha256, ErrorCode Code);

    private sealed class Harness
    {
        public Harness()
        {
            (ImportContent content, ImportPlan plan, ImportDecisions decisions) = BuildStoredPreview();
            Events = [];
            Previews = new FakePreviewStore(
                new StoredImportPreview(
                    s_previewId,
                    s_connectionId,
                    "Shopify",
                    "shop.example",
                    Guid.NewGuid(),
                    "products.csv",
                    new string('a', 64),
                    100,
                    2,
                    7,
                    "each",
                    decisions,
                    plan.OutcomeCounts,
                    ImportPreviewStatus.Active,
                    s_now.AddHours(-1),
                    s_now.AddHours(23),
                    "etag"),
                content,
                plan);
            Facts = new FakeFactsReader();
            Writer = new FakeCatalogWriter();
            Mappings = new FakeMappingStore();
            Runs = new FakeRunStore();
            Audit = new RecordingAuditSink();
            FailureAuditor = new FakeFailureAuditor(Events);
            UseCase = new ApplyImportPreviewUseCase(
                new FakeTransactionRunner(Events),
                Previews,
                Facts,
                Writer,
                new FakeCatalogReader(),
                Mappings,
                new FakeReferenceStore(),
                Runs,
                Audit,
                FailureAuditor,
                new NoUniquenessViolationClassifier(),
                new IdempotencyPipeline(new InMemoryIdempotencyStore()),
                new FakeIdentifierGenerator(s_runId),
                new MutableTimeProvider(s_now));
        }

        public List<string> Events { get; }

        public FakePreviewStore Previews { get; }

        public FakeFactsReader Facts { get; }

        public FakeCatalogWriter Writer { get; }

        public FakeMappingStore Mappings { get; }

        public FakeRunStore Runs { get; }

        public RecordingAuditSink Audit { get; }

        public FakeFailureAuditor FailureAuditor { get; }

        public ApplyImportPreviewUseCase UseCase { get; }
    }

    private sealed class FakeTransactionRunner : ITransactionRunner
    {
        private readonly List<string> _events;

        public FakeTransactionRunner(List<string> events) => _events = events;

        public async Task<Result<T>> RunAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken)
        {
            Result<T> result = await work(cancellationToken);
            _events.Add(result.IsSuccess ? "commit" : "rollback");
            return result;
        }
    }

    private sealed class NoUniquenessViolationClassifier : IUniquenessViolationClassifier
    {
        public bool IsUniquenessViolation(Exception exception) => false;
    }

    private sealed class FakeFailureAuditor : IImportFailureAuditor
    {
        private readonly List<string> _events;
        private readonly List<FailureRecord> _failures = [];

        public FakeFailureAuditor(List<string> events) => _events = events;

        public IReadOnlyList<FailureRecord> Failures => _failures;

        public Task RecordFailedApplyAsync(Guid previewId, string fileSha256, ErrorCode code, ActorContext actor, CancellationToken cancellationToken)
        {
            _events.Add("failureAudit");
            _failures.Add(new FailureRecord(previewId, fileSha256, code));
            return Task.CompletedTask;
        }
    }

    private sealed class FakePreviewStore : IImportPreviewStore
    {
        private readonly StoredImportPreview _header;
        private readonly ImportContent _content;
        private readonly ImportPlan _plan;
        private readonly List<Guid> _appliedRunIds = [];

        public FakePreviewStore(StoredImportPreview header, ImportContent content, ImportPlan plan)
        {
            _header = header;
            _content = content;
            _plan = plan;
        }

        public IReadOnlyList<Guid> AppliedRunIds => _appliedRunIds;

        public bool ClaimResult { get; set; } = true;

        public Task<StoredImportPreview?> GetAsync(Guid previewId, CancellationToken cancellationToken)
            => Task.FromResult<StoredImportPreview?>(previewId == _header.PreviewId ? _header : null);

        public Task<ImportContent?> GetContentAsync(Guid previewId, CancellationToken cancellationToken)
            => Task.FromResult<ImportContent?>(_content);

        public Task<ImportPlan?> GetPlanAsync(Guid previewId, CancellationToken cancellationToken)
            => Task.FromResult<ImportPlan?>(_plan);

        public Task<bool> TryClaimForApplyAsync(Guid previewId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
            => Task.FromResult(ClaimResult);

        public Task MarkAppliedAsync(Guid previewId, Guid runId, CancellationToken cancellationToken)
        {
            _appliedRunIds.Add(runId);
            return Task.CompletedTask;
        }

        public Task<Guid> SaveAsync(NewImportPreview preview, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> SaveDecisionsAsync(
            Guid previewId,
            string expectedVersion,
            ImportDecisions decisions,
            ImportPlan plan,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> PurgeExpiredAsync(DateTimeOffset nowUtc, int batchSize, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeFactsReader : IImportCatalogFactsReader
    {
        public ImportCatalogFacts Facts { get; set; } = new([], [], [], []);

        public Task<ImportCatalogFacts> LoadAsync(string platform, string account, CancellationToken cancellationToken)
            => Task.FromResult(Facts);
    }

    private sealed class FakeCatalogWriter : ICatalogWriter
    {
        private readonly List<CreateProductRequest> _products = [];
        private readonly List<CreateVariantRequest> _variants = [];

        public IReadOnlyList<CreateProductRequest> Products => _products;

        public IReadOnlyList<CreateVariantRequest> Variants => _variants;

        public string? FailSku { get; set; }

        public Task<Result<Guid>> CreateProductAsync(CreateProductRequest request, ActorContext actor, CancellationToken cancellationToken)
        {
            _products.Add(request);
            return Task.FromResult(Result.Success(Guid.NewGuid()));
        }

        public Task<Result<Guid>> CreateVariantAsync(CreateVariantRequest request, ActorContext actor, CancellationToken cancellationToken)
        {
            if (request.Sku == FailSku)
            {
                return Task.FromResult(Result.Failure<Guid>(ErrorCode.DuplicateSku, "The SKU already exists."));
            }

            _variants.Add(request);
            return Task.FromResult(Result.Success(Guid.NewGuid()));
        }

        public Task<Result> UpdateProductAsync(UpdateProductRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> UpdateVariantAsync(UpdateVariantRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<Guid>> CreatePieceAsync(CreatePieceRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> PublishAsync(PublicationTransitionRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> WithdrawAsync(PublicationTransitionRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> ArchiveAsync(CatalogRef target, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> UnarchiveAsync(CatalogRef target, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> SetWoodCompositionAsync(SetWoodCompositionRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeCatalogReader : ICatalogReader
    {
        public Task<PenguinPlank.Application.Common.Page<ProductView>> ListProductsAsync(ProductQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ProductView?> GetProductAsync(Guid productId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PenguinPlank.Application.Common.Page<ProductVariantView>> ListVariantsAsync(CatalogQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ProductVariantView?> GetVariantAsync(Guid variantId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PenguinPlank.Application.Common.Page<ProductPieceView>> ListPiecesAsync(PieceQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ProductPieceView?> GetPieceAsync(Guid pieceId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeMappingStore : IEntityMappingStore
    {
        private readonly List<EntityMappingRequest> _requests = [];

        public IReadOnlyList<EntityMappingRequest> Requests => _requests;

        public Task<Result<EntityMappingRecord>> MapAsync(EntityMappingRequest request, CancellationToken cancellationToken)
        {
            _requests.Add(request);
            return Task.FromResult(Result.Success(new EntityMappingRecord(
                Guid.NewGuid(), request.ConnectionId, request.Platform, request.Account, request.ExternalId, request.OwnerType, request.InternalId)));
        }

        public Task<EntityMappingRecord?> FindAsync(string platform, string account, string externalId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<Result<IReadOnlyList<MappingSuggestion>>> SuggestSkuMatchesAsync(
            Guid connectionId,
            IReadOnlyList<ExternalSkuCandidate> candidates,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeReferenceStore : IExternalReferenceStore
    {
        public Task AddProductRefAsync(Guid productId, string platform, string externalId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task AddVariantRefAsync(Guid variantId, string platform, string externalId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeRunStore : IImportRunStore
    {
        private readonly List<NewImportRun> _added = [];

        public IReadOnlyList<NewImportRun> Added => _added;

        public ImportRunRecord? ExistingRun { get; set; }

        public Task AddAsync(NewImportRun run, CancellationToken cancellationToken)
        {
            _added.Add(run);
            return Task.CompletedTask;
        }

        public Task<ImportRunRecord?> GetAsync(Guid runId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ImportRunRecord?> FindByPreviewAsync(Guid previewId, CancellationToken cancellationToken) => Task.FromResult(ExistingRun);

        public Task<ImportRunRecord?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DateTimeOffset?> FindLastAppliedAsync(Guid connectionId, string fileSha256, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<string, (PayloadHash Hash, ResultRef? Result)> _records = new(StringComparer.Ordinal);

        public Task<IdempotencyOutcome> BeginAsync(
            IdempotencyKey key,
            Caller caller,
            Operation operation,
            PayloadHash payloadHash,
            CancellationToken cancellationToken)
        {
            Assert.Equal(ApplyImportPreviewUseCase.OperationName, operation.Name);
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
