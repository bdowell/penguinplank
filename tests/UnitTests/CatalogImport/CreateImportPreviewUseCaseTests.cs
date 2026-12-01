using System.Security.Cryptography;
using System.Text;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;
using UnitTests.Catalog.UseCases;

namespace UnitTests.CatalogImport;

public class CreateImportPreviewUseCaseTests
{
    private const string CostSentinel = "COST-SENTINEL-7731.19";
    private const string ValidKey = "preview-key-1";

    private static readonly DateTimeOffset s_now = new(2025, 3, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_previewId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_connectionId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly string s_csv =
        "Handle,Title,Type,Option1 Name,Option1 Value,Variant SKU,Variant Price,Cost per item\r\n"
        + "mug,Mug,Mug,Title,Default Title,SKU-1,10.00," + CostSentinel + "\r\n"
        + "plate,Plate,Plate,Title,Default Title,SKU-2,5.00,1.00\r\n";

    [Fact]
    public async Task ExecuteAsync_ValidFile_StoresPreviewWithBothBlobsAndAuditsCreationAsync()
    {
        // Arrange
        Harness harness = new();
        ActorContext actor = Owner();

        // Act
        Result<Guid> result = await harness.UseCase.ExecuteAsync(Request(), actor, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(s_previewId, result.Value);
        NewImportPreview stored = Assert.Single(harness.Previews.Saved);
        Assert.Equal(s_connectionId, stored.ConnectionId);
        Assert.Equal("Shopify", stored.Platform);
        Assert.Equal("shop.example", stored.Account);
        Assert.Equal(actor.UserId, stored.CreatedByUserId);
        Assert.Equal("products.csv", stored.FileName);
        Assert.Equal("each", stored.UnitOfMeasure);
        Assert.Equal(Sha256(s_csv), stored.FileSha256);
        Assert.Equal(Encoding.UTF8.GetByteCount(s_csv), stored.FileSizeBytes);
        Assert.Equal(2, stored.RecordCount);
        Assert.Equal(8, stored.ColumnCount);
        Assert.Equal(s_now, stored.CreatedAtUtc);
        Assert.Equal(s_now.AddHours(24), stored.ExpiresAtUtc);
        Assert.Equal(2, stored.Plan.OutcomeCounts[ImportRowOutcome.Create]);
        Assert.Equal(2, stored.Content.Records.Count);
        Assert.Equal(["Cost per item"], stored.Content.ToParseResult().Header.NotImportedColumns);
        Assert.DoesNotContain(stored.Content.Records.SelectMany(record => record.Values), value => value == CostSentinel);
        Assert.Empty(stored.Decisions.TypeTracking);
        Assert.False(stored.Decisions.IncludeArchived);
    }

    [Fact]
    public async Task ExecuteAsync_ValidFile_WritesPreviewCreatedAuditEntryWithPermittedDetailsOnlyAsync()
    {
        // Arrange
        Harness harness = new();
        ActorContext actor = Owner();

        // Act
        await harness.UseCase.ExecuteAsync(Request(), actor, CancellationToken.None);

        // Assert
        AuditEntry entry = Assert.Single(harness.Audit.Entries);
        Assert.Equal("ImportPreviewCreated", entry.Action);
        Assert.Equal("ImportPreview", entry.EntityType);
        Assert.Equal(s_previewId, entry.EntityId);
        Assert.Equal(actor.UserId, entry.ActorId);
        Assert.Equal(s_now, entry.Timestamp);
        Assert.Contains("FileName=products.csv", entry.PermittedChangeSummary);
        Assert.Contains("FileSha256=" + Sha256(s_csv), entry.PermittedChangeSummary);
        Assert.Contains("Counts=Create=2,Update=0,Unchanged=0,Skipped=0,Error=0", entry.PermittedChangeSummary);
        Assert.DoesNotContain(CostSentinel, entry.PermittedChangeSummary);
        Assert.DoesNotContain("SKU-1", entry.PermittedChangeSummary);
    }

    [Fact]
    public async Task ExecuteAsync_FileAppliedBefore_AddsInfoMessageWithEarlierApplyDateAsync()
    {
        // Arrange
        Harness harness = new();
        harness.Runs.LastApplied = new DateTimeOffset(2025, 1, 15, 8, 30, 0, TimeSpan.Zero);

        // Act
        await harness.UseCase.ExecuteAsync(Request(), Owner(), CancellationToken.None);

        // Assert
        Assert.Equal((s_connectionId, Sha256(s_csv)), harness.Runs.LastQuery);
        ImportMessage message = Assert.Single(
            harness.Previews.Saved.Single().Plan.Rows.SelectMany(row => row.Messages),
            candidate => candidate.Code == ImportMessageCodes.AlreadyAppliedFile);
        Assert.Equal(ImportSeverity.Info, message.Severity);
        Assert.Contains("2025-01-15", message.Description);
    }

    [Fact]
    public async Task ExecuteAsync_FileNeverApplied_AddsNoEarlierApplyMessageAsync()
    {
        // Arrange
        Harness harness = new();

        // Act
        await harness.UseCase.ExecuteAsync(Request(), Owner(), CancellationToken.None);

        // Assert
        Assert.DoesNotContain(
            harness.Previews.Saved.Single().Plan.Rows.SelectMany(row => row.Messages),
            message => message.Code == ImportMessageCodes.AlreadyAppliedFile);
    }

    [Fact]
    public async Task ExecuteAsync_IncludeArchivedAndPaddedUnit_StoresTrimmedUnitAndDecisionAsync()
    {
        // Arrange
        Harness harness = new();

        // Act
        await harness.UseCase.ExecuteAsync(
            Request() with { IncludeArchived = true, UnitOfMeasure = "  each  " },
            Owner(),
            CancellationToken.None);

        // Assert
        NewImportPreview stored = Assert.Single(harness.Previews.Saved);
        Assert.Equal("each", stored.UnitOfMeasure);
        Assert.True(stored.Decisions.IncludeArchived);
    }

    [Fact]
    public async Task ExecuteAsync_UnknownConnection_RejectsWithValidationAndStoresNothingAsync()
    {
        // Arrange
        Harness harness = new();
        harness.Connections.Connection = null;

        // Act
        Result<Guid> result = await harness.UseCase.ExecuteAsync(Request(), Owner(), CancellationToken.None);

        // Assert
        AssertRejectedWithoutSideEffects(harness, result, ErrorCode.Validation);
    }

    [Fact]
    public async Task ExecuteAsync_NonShopifyConnection_RejectsWithValidationAndStoresNothingAsync()
    {
        // Arrange
        Harness harness = new();
        harness.Connections.Connection = new ImportConnection(s_connectionId, "Etsy", "shop.example");

        // Act
        Result<Guid> result = await harness.UseCase.ExecuteAsync(Request(), Owner(), CancellationToken.None);

        // Assert
        AssertRejectedWithoutSideEffects(harness, result, ErrorCode.Validation);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ExecuteAsync_MissingIdempotencyKey_RejectsWithValidationAndStoresNothingAsync(string? key)
    {
        // Arrange
        Harness harness = new();

        // Act
        Result<Guid> result = await harness.UseCase.ExecuteAsync(
            Request() with { IdempotencyKey = key }, Owner(), CancellationToken.None);

        // Assert
        AssertRejectedWithoutSideEffects(harness, result, ErrorCode.Validation);
    }

    [Fact]
    public async Task ExecuteAsync_OverlongIdempotencyKey_RejectsWithValidationAsync()
    {
        // Arrange
        Harness harness = new();

        // Act
        Result<Guid> result = await harness.UseCase.ExecuteAsync(
            Request() with { IdempotencyKey = new string('k', IdempotencyKey.MaxLength + 1) },
            Owner(),
            CancellationToken.None);

        // Assert
        AssertRejectedWithoutSideEffects(harness, result, ErrorCode.Validation);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("123456789012345678901234567890123")]
    public async Task ExecuteAsync_InvalidUnitOfMeasure_RejectsWithValidationAndStoresNothingAsync(string? unit)
    {
        // Arrange
        Harness harness = new();

        // Act
        Result<Guid> result = await harness.UseCase.ExecuteAsync(
            Request() with { UnitOfMeasure = unit }, Owner(), CancellationToken.None);

        // Assert
        AssertRejectedWithoutSideEffects(harness, result, ErrorCode.Validation);
    }

    [Fact]
    public async Task ExecuteAsync_StaffActor_RejectsWithForbiddenAndStoresNothingAsync()
    {
        // Arrange
        Harness harness = new();

        // Act
        Result<Guid> result = await harness.UseCase.ExecuteAsync(
            Request(), new ActorContext(Guid.NewGuid(), Role.Staff), CancellationToken.None);

        // Assert
        AssertRejectedWithoutSideEffects(harness, result, ErrorCode.Forbidden);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Handle,Title,Variant SKU\r\n")]
    [InlineData("Title,Variant SKU\r\nMug,SKU-1\r\n")]
    public async Task ExecuteAsync_FileLevelFailure_RejectsFileAndStoresNothingAsync(string csv)
    {
        // Arrange
        Harness harness = new();

        // Act
        Result<Guid> result = await harness.UseCase.ExecuteAsync(
            Request(csv), Owner(), CancellationToken.None);

        // Assert
        AssertRejectedWithoutSideEffects(harness, result, ErrorCode.ImportFileRejected);
        Assert.Equal(0, harness.Facts.LoadCount);
    }

    [Fact]
    public async Task ExecuteAsync_InvalidUtf8_RejectsFileAndStoresNothingAsync()
    {
        // Arrange
        Harness harness = new();
        byte[] bytes = [.. Encoding.UTF8.GetBytes("Handle,Title,Variant SKU\r\n"), 0xC3, 0x28, 0x0D, 0x0A];

        // Act
        Result<Guid> result = await harness.UseCase.ExecuteAsync(
            Request() with { FileContent = bytes }, Owner(), CancellationToken.None);

        // Assert
        AssertRejectedWithoutSideEffects(harness, result, ErrorCode.ImportFileRejected);
    }

    [Fact]
    public async Task ExecuteAsync_FileOverSizeLimit_RejectsWithUploadRejectedAndStoresNothingAsync()
    {
        // Arrange
        Harness harness = new(new CatalogImportOptions { MaxFileBytes = 20 });

        // Act
        Result<Guid> result = await harness.UseCase.ExecuteAsync(Request(), Owner(), CancellationToken.None);

        // Assert
        AssertRejectedWithoutSideEffects(harness, result, ErrorCode.UploadRejected);
    }

    [Fact]
    public async Task ExecuteAsync_SameKeyAndPayloadTwice_ReturnsOriginalPreviewWithoutStoringAnotherAsync()
    {
        // Arrange
        Harness harness = new();
        ActorContext actor = Owner();
        Result<Guid> first = await harness.UseCase.ExecuteAsync(Request(), actor, CancellationToken.None);

        // Act
        Result<Guid> second = await harness.UseCase.ExecuteAsync(Request(), actor, CancellationToken.None);

        // Assert
        Assert.True(second.IsSuccess);
        Assert.Equal(first.Value, second.Value);
        Assert.Single(harness.Previews.Saved);
        Assert.Single(harness.Audit.Entries);
        Assert.Equal(1, harness.Facts.LoadCount);
    }

    [Fact]
    public async Task ExecuteAsync_SameKeyAfterPreviewExpired_ReturnsPreviewNotFoundAsync()
    {
        // Arrange
        Harness harness = new();
        ActorContext actor = Owner();
        await harness.UseCase.ExecuteAsync(Request(), actor, CancellationToken.None);
        harness.Clock.SetUtcNow(s_now.AddHours(25));

        // Act
        Result<Guid> replay = await harness.UseCase.ExecuteAsync(Request(), actor, CancellationToken.None);

        // Assert
        Assert.True(replay.IsFailure);
        Assert.Equal(ErrorCode.ImportPreviewNotFound, replay.Error.Code);
    }

    [Theory]
    [InlineData("unit")]
    [InlineData("archived")]
    [InlineData("fileName")]
    [InlineData("file")]
    public async Task ExecuteAsync_SameKeyDifferentPayload_ReturnsIdempotencyConflictAsync(string changed)
    {
        // Arrange
        Harness harness = new();
        ActorContext actor = Owner();
        await harness.UseCase.ExecuteAsync(Request(), actor, CancellationToken.None);
        CreateImportPreviewRequest different = changed switch
        {
            "unit" => Request() with { UnitOfMeasure = "box" },
            "archived" => Request() with { IncludeArchived = true },
            "fileName" => Request() with { FileName = "other.csv" },
            _ => Request(s_csv + "bowl,Bowl,Bowl,Title,Default Title,SKU-3,1.00,1.00\r\n"),
        };

        // Act
        Result<Guid> result = await harness.UseCase.ExecuteAsync(different, actor, CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.IdempotencyConflict, result.Error.Code);
        Assert.Single(harness.Previews.Saved);
    }

    [Fact]
    public async Task ExecuteAsync_SameKeyReservedButNeverCompleted_ReturnsIdempotencyConflictAsync()
    {
        // Arrange
        Harness harness = new();
        harness.Previews.FailNextSave = true;
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.UseCase.ExecuteAsync(Request(), Owner(), CancellationToken.None));

        // Act
        Result<Guid> retry = await harness.UseCase.ExecuteAsync(Request(), Owner(), CancellationToken.None);

        // Assert
        Assert.True(retry.IsFailure);
        Assert.Equal(ErrorCode.IdempotencyConflict, retry.Error.Code);
    }

    [Fact]
    public async Task ExecuteAsync_StoreFails_PropagatesAndWritesNoAuditEntryAsync()
    {
        // Arrange
        Harness harness = new();
        harness.Previews.FailNextSave = true;

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.UseCase.ExecuteAsync(Request(), Owner(), CancellationToken.None));

        // Assert
        Assert.Empty(harness.Audit.Entries);
        Assert.Empty(harness.Previews.Saved);
    }

    [Fact]
    public async Task ExecuteAsync_CancelledToken_ThrowsAndStoresNothingAsync()
    {
        // Arrange
        Harness harness = new();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => harness.UseCase.ExecuteAsync(Request(), Owner(), cancellation.Token));

        // Assert
        Assert.Empty(harness.Previews.Saved);
        Assert.Empty(harness.Audit.Entries);
    }

    [Fact]
    public void BuildPayload_EachInput_ChangesThePayload()
    {
        string baseline = CreateImportPreviewUseCase.BuildPayload("abc", s_connectionId, "each", false, "a.csv");

        Assert.NotEqual(baseline, CreateImportPreviewUseCase.BuildPayload("abd", s_connectionId, "each", false, "a.csv"));
        Assert.NotEqual(baseline, CreateImportPreviewUseCase.BuildPayload("abc", Guid.NewGuid(), "each", false, "a.csv"));
        Assert.NotEqual(baseline, CreateImportPreviewUseCase.BuildPayload("abc", s_connectionId, "box", false, "a.csv"));
        Assert.NotEqual(baseline, CreateImportPreviewUseCase.BuildPayload("abc", s_connectionId, "each", true, "a.csv"));
        Assert.NotEqual(baseline, CreateImportPreviewUseCase.BuildPayload("abc", s_connectionId, "each", false, "b.csv"));
        Assert.Equal(baseline, CreateImportPreviewUseCase.BuildPayload("abc", s_connectionId, "each", false, "a.csv"));
    }

    private static void AssertRejectedWithoutSideEffects(Harness harness, Result<Guid> result, ErrorCode expected)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(expected, result.Error.Code);
        Assert.Empty(harness.Previews.Saved);
        Assert.Empty(harness.Audit.Entries);
    }

    private static ActorContext Owner() => new(Guid.NewGuid(), Role.Owner);

    private static CreateImportPreviewRequest Request(string? csv = null)
    {
        return new CreateImportPreviewRequest(
            s_connectionId,
            "each",
            IncludeArchived: false,
            FileName: @"C:\exports\products.csv",
            FileContent: Encoding.UTF8.GetBytes(csv ?? s_csv),
            IdempotencyKey: ValidKey);
    }

    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private sealed class Harness
    {
        public Harness(CatalogImportOptions? options = null)
        {
            Connections = new FakeConnectionReader(new ImportConnection(s_connectionId, "Shopify", "shop.example"));
            Facts = new FakeFactsReader();
            Previews = new RecordingPreviewStore();
            Runs = new FakeRunStore();
            Audit = new RecordingAuditSink();
            Clock = new MutableTimeProvider(s_now);
            UseCase = new CreateImportPreviewUseCase(
                Connections,
                Facts,
                Previews,
                Runs,
                Audit,
                new IdempotencyPipeline(new InMemoryIdempotencyStore()),
                new FakeIdentifierGenerator(s_previewId),
                Clock,
                options ?? new CatalogImportOptions());
        }

        public FakeConnectionReader Connections { get; }

        public FakeFactsReader Facts { get; }

        public RecordingPreviewStore Previews { get; }

        public FakeRunStore Runs { get; }

        public RecordingAuditSink Audit { get; }

        public MutableTimeProvider Clock { get; }

        public CreateImportPreviewUseCase UseCase { get; }
    }

    private sealed class FakeConnectionReader : IImportConnectionReader
    {
        public FakeConnectionReader(ImportConnection? connection) => Connection = connection;

        public ImportConnection? Connection { get; set; }

        public Task<ImportConnection?> GetAsync(Guid connectionId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Connection is not null && Connection.Id == connectionId ? Connection : null);
        }
    }

    private sealed class FakeFactsReader : IImportCatalogFactsReader
    {
        public int LoadCount { get; private set; }

        public Task<ImportCatalogFacts> LoadAsync(string platform, string account, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LoadCount++;
            return Task.FromResult(new ImportCatalogFacts([], [], [], []));
        }
    }

    private sealed class FakeRunStore : IImportRunStore
    {
        public DateTimeOffset? LastApplied { get; set; }

        public (Guid ConnectionId, string FileSha256)? LastQuery { get; private set; }

        public Task<DateTimeOffset?> FindLastAppliedAsync(Guid connectionId, string fileSha256, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastQuery = (connectionId, fileSha256);
            return Task.FromResult(LastApplied);
        }

        public Task AddAsync(NewImportRun run, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ImportRunRecord?> GetAsync(Guid runId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ImportRunRecord?> FindByPreviewAsync(Guid previewId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ImportRunRecord?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RecordingPreviewStore : IImportPreviewStore
    {
        private readonly List<NewImportPreview> _saved = [];

        public IReadOnlyList<NewImportPreview> Saved => _saved;

        public bool FailNextSave { get; set; }

        public Task<Guid> SaveAsync(NewImportPreview preview, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FailNextSave)
            {
                FailNextSave = false;
                throw new InvalidOperationException("The preview store is unavailable.");
            }

            _saved.Add(preview);
            return Task.FromResult(preview.PreviewId);
        }

        public Task<StoredImportPreview?> GetAsync(Guid previewId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            NewImportPreview? preview = _saved.FirstOrDefault(candidate => candidate.PreviewId == previewId);
            if (preview is null)
            {
                return Task.FromResult<StoredImportPreview?>(null);
            }

            return Task.FromResult<StoredImportPreview?>(new StoredImportPreview(
                preview.PreviewId,
                preview.ConnectionId,
                preview.Platform,
                preview.Account,
                preview.CreatedByUserId,
                preview.FileName,
                preview.FileSha256,
                preview.FileSizeBytes,
                preview.RecordCount,
                preview.ColumnCount,
                preview.UnitOfMeasure,
                preview.Decisions,
                preview.Plan.OutcomeCounts,
                ImportPreviewStatus.Active,
                preview.CreatedAtUtc,
                preview.ExpiresAtUtc,
                "etag"));
        }

        public Task<ImportContent?> GetContentAsync(Guid previewId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ImportPlan?> GetPlanAsync(Guid previewId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> SaveDecisionsAsync(
            Guid previewId,
            string expectedVersion,
            ImportDecisions decisions,
            ImportPlan plan,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> TryClaimForApplyAsync(Guid previewId, DateTimeOffset nowUtc, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MarkAppliedAsync(Guid previewId, Guid runId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> PurgeExpiredAsync(DateTimeOffset nowUtc, int batchSize, CancellationToken cancellationToken) => throw new NotSupportedException();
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
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(CreateImportPreviewUseCase.OperationName, operation.Name);
            if (_records.TryGetValue(key.Value, out (PayloadHash Hash, ResultRef? Result) existing))
            {
                return Task.FromResult(IdempotencyDecision.ForExisting(existing.Hash, payloadHash, existing.Result));
            }

            _records[key.Value] = (payloadHash, null);
            return Task.FromResult(IdempotencyOutcome.New);
        }

        public Task CompleteAsync(IdempotencyKey key, ResultRef result, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _records[key.Value] = (_records[key.Value].Hash, result);
            return Task.CompletedTask;
        }
    }
}
