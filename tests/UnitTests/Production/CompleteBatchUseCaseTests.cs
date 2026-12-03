using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

/// <summary>
/// Unit tests for <see cref="CompleteBatchUseCase"/> with hand-written boundaries and an in-memory
/// <see cref="IIdempotencyStore"/>: dispositions, pieces and receipt lines, retry and conflict behavior, and
/// rollback when a later step fails (requirements 5.1 to 5.14).
/// </summary>
public sealed class CompleteBatchUseCaseTests
{
    private const string Key = "key-1";
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);

    [Fact]
    public async Task CompleteAsync_SerializedAccepted_CreatesOnePiecePerUnitAndOneReceiptLinePerPieceAsync()
    {
        var harness = new Harness();
        harness.AddLine(Harness.SerializedVariant, 3);

        Result<BatchCompletionResult> result = await harness.CompleteAsync(Key, harness.Accept(3));

        Assert.True(result.IsSuccess);
        BatchCompletionRecord saved = Assert.Single(harness.Store.Saved);
        Assert.Equal(3, saved.Pieces.Count);
        Assert.All(saved.Pieces, piece => Assert.Equal(harness.CareVersionInEffect, piece.CareProfileVersionId));
        ReceiveStockRequest receipt = Assert.Single(harness.Stock.Receipts);
        Assert.Equal(harness.Store.WorkshopLocationId, receipt.LocationId);
        Assert.Equal(3, receipt.Lines.Count);
        Assert.All(receipt.Lines, line => Assert.Equal(1, line.Quantity));
        Assert.Equal(
            saved.Pieces.Select(piece => piece.PieceId).Order(),
            receipt.Lines.Select(line => line.PieceId!.Value).Order());
        Assert.Equal(3, result.Value.AcceptedQuantity);
    }

    [Fact]
    public async Task CompleteAsync_QuantityTrackedAccepted_RecordsOneReceiptLineAndNoPiecesAsync()
    {
        var harness = new Harness();
        harness.AddLine(Harness.QuantityVariant, 8);

        Result<BatchCompletionResult> result = await harness.CompleteAsync(Key, harness.Accept(8));

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Store.Saved.Single().Pieces);
        StockLineRequest line = Assert.Single(Assert.Single(harness.Stock.Receipts).Lines);
        Assert.Equal(Harness.QuantityVariant, line.VariantId);
        Assert.Equal(8, line.Quantity);
        Assert.Null(line.PieceId);
    }

    [Fact]
    public async Task CompleteAsync_OnlyReworkAndScrap_CreatesNoPieceAndNoReceiptAsync()
    {
        var harness = new Harness();
        Guid line = harness.AddLine(Harness.SerializedVariant, 5);

        Result<BatchCompletionResult> result = await harness.CompleteAsync(
            Key,
            new LineDispositionRequest { LineId = line, Rework = 3, Scrap = 2, ReworkStageId = harness.Sand, ScrapReason = " warped " });

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Stock.Receipts);
        BatchCompletionRecord saved = Assert.Single(harness.Store.Saved);
        Assert.Empty(saved.Pieces);
        CompletedLineRecord decided = Assert.Single(saved.Lines);
        Assert.Equal(0, decided.Accepted);
        Assert.Equal("warped", decided.ScrapReason);
        Assert.Equal(harness.Sand, decided.ReworkReturn!.StageId);
        Assert.Equal(harness.GlueUp, decided.PriorStageId);
        Assert.Equal(3, result.Value.ReworkQuantity);
        Assert.Equal(2, result.Value.ScrapQuantity);
        Assert.Equal(s_staff.UserId, saved.ActorUserId);
        Assert.Equal(harness.Clock.GetUtcNow(), saved.CompletedAtUtc);
    }

    [Fact]
    public async Task CompleteAsync_ReworkStageWithWait_RecordsWaitUntilAsync()
    {
        var harness = new Harness();
        Guid line = harness.AddLine(Harness.QuantityVariant, 2);

        await harness.CompleteAsync(Key, new LineDispositionRequest { LineId = line, Rework = 2, ReworkStageId = harness.Cure });

        ReworkReturnRecord rework = harness.Store.Saved.Single().Lines.Single().ReworkReturn!;
        Assert.Equal(harness.Clock.GetUtcNow().AddHours(24), rework.WaitUntilUtc);
    }

    [Fact]
    public async Task CompleteAsync_MixedOutput_ReceivesOnlyAcceptedAndReportsReworkAndScrapAsync()
    {
        var harness = new Harness();
        Guid line = harness.AddLine(Harness.QuantityVariant, 10);

        Result<BatchCompletionResult> result = await harness.CompleteAsync(
            Key,
            new LineDispositionRequest
            {
                LineId = line,
                Accepted = 6,
                Rework = 3,
                Scrap = 1,
                ReworkStageId = harness.Sand,
                ScrapReason = "split",
            });

        Assert.True(result.IsSuccess);
        Assert.Equal(6, Assert.Single(Assert.Single(harness.Stock.Receipts).Lines).Quantity);
        CompletedLineResult recorded = Assert.Single(result.Value.Lines);
        Assert.Equal((6, 3, 1), (recorded.AcceptedQuantity, recorded.ReworkQuantity, recorded.ScrapQuantity));
    }

    [Fact]
    public async Task CompleteAsync_SplitParent_IsSkippedAndSublotsAreDispositionedAsync()
    {
        var harness = new Harness();
        Guid parent = harness.AddLine(Harness.QuantityVariant, 10, LineDispositions.Split);
        Guid first = harness.AddLine(Harness.QuantityVariant, 4);
        Guid second = harness.AddLine(Harness.QuantityVariant, 6);

        Result<BatchCompletionResult> result = await harness.CompleteAsync(
            Key,
            new LineDispositionRequest { LineId = first, Accepted = 4 },
            new LineDispositionRequest { LineId = second, Accepted = 6 });

        Assert.True(result.IsSuccess);
        Assert.DoesNotContain(harness.Store.Saved.Single().Lines, line => line.LineId == parent);
        Assert.Equal(10, Assert.Single(harness.Stock.Receipts).Lines.Sum(line => line.Quantity));
    }

    [Fact]
    public async Task CompleteAsync_DispositionForSplitParent_ReturnsValidationAsync()
    {
        var harness = new Harness();
        Guid parent = harness.AddLine(Harness.QuantityVariant, 10, LineDispositions.Split);
        Guid sublot = harness.AddLine(Harness.QuantityVariant, 10);

        Result<BatchCompletionResult> result = await harness.CompleteAsync(
            Key,
            new LineDispositionRequest { LineId = parent, Accepted = 10 },
            new LineDispositionRequest { LineId = sublot, Accepted = 10 });

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Saved);
        Assert.Empty(harness.Stock.Receipts);
    }

    [Fact]
    public async Task CompleteAsync_LineWithoutDisposition_ReturnsDispositionIncompleteAndChangesNothingAsync()
    {
        var harness = new Harness();
        Guid first = harness.AddLine(Harness.QuantityVariant, 4);
        harness.AddLine(Harness.QuantityVariant, 6);

        Result<BatchCompletionResult> result = await harness.CompleteAsync(
            Key,
            new LineDispositionRequest { LineId = first, Accepted = 4 });

        Assert.Equal(ErrorCode.DispositionIncomplete, result.Error.Code);
        Assert.Empty(harness.Store.Saved);
        Assert.Empty(harness.Stock.Receipts);
    }

    [Fact]
    public async Task CompleteAsync_QuantitiesDoNotSum_ReturnsDispositionIncompleteAsync()
    {
        var harness = new Harness();
        Guid line = harness.AddLine(Harness.QuantityVariant, 5);

        Result<BatchCompletionResult> result = await harness.CompleteAsync(
            Key,
            new LineDispositionRequest { LineId = line, Accepted = 4 });

        Assert.Equal(ErrorCode.DispositionIncomplete, result.Error.Code);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task CompleteAsync_NoLines_ReturnsDispositionIncompleteAsync()
    {
        var harness = new Harness();
        harness.AddLine(Harness.QuantityVariant, 5);

        Result<BatchCompletionResult> result = await harness.UseCase.CompleteAsync(
            new CompleteBatchRequest { BatchId = harness.BatchId, Lines = [] },
            Key,
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.DispositionIncomplete, result.Error.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task CompleteAsync_MissingKey_ReturnsValidationAsync(string? key)
    {
        var harness = new Harness();
        Guid line = harness.AddLine(Harness.QuantityVariant, 5);

        Result<BatchCompletionResult> result = await harness.CompleteAsync(
            key,
            new LineDispositionRequest { LineId = line, Accepted = 5 });

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, harness.IdempotencyStore.BeginCount);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task CompleteAsync_UnknownBatch_ReturnsNotFoundAsync()
    {
        var harness = new Harness();
        harness.Store.Batch = null;

        Result<BatchCompletionResult> result = await harness.UseCase.CompleteAsync(
            new CompleteBatchRequest { BatchId = Guid.NewGuid(), Lines = [new LineDispositionRequest { LineId = Guid.NewGuid(), Accepted = 1 }] },
            Key,
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task CompleteAsync_RetryWithSameKeyAndPayload_ReplaysWithoutSecondEffectAsync()
    {
        var harness = new Harness();
        harness.AddLine(Harness.SerializedVariant, 2);

        Result<BatchCompletionResult> first = await harness.CompleteAsync(Key, harness.Accept(2));
        Result<BatchCompletionResult> retry = await harness.CompleteAsync(Key, harness.Accept(2));

        Assert.True(first.IsSuccess);
        Assert.True(retry.IsSuccess);
        Assert.Equal(first.Value.BatchId, retry.Value.BatchId);
        Assert.Equal(first.Value.AcceptedQuantity, retry.Value.AcceptedQuantity);
        Assert.Single(harness.Store.Saved);
        Assert.Single(harness.Stock.Receipts);
    }

    [Fact]
    public async Task CompleteAsync_RetryWithLinesInAnotherOrder_IsTheSamePayloadAsync()
    {
        var harness = new Harness();
        Guid first = harness.AddLine(Harness.QuantityVariant, 1);
        Guid second = harness.AddLine(Harness.QuantityVariant, 2);

        Result<BatchCompletionResult> original = await harness.CompleteAsync(
            Key,
            new LineDispositionRequest { LineId = first, Accepted = 1 },
            new LineDispositionRequest { LineId = second, Accepted = 2 });
        Result<BatchCompletionResult> reordered = await harness.CompleteAsync(
            Key,
            new LineDispositionRequest { LineId = second, Accepted = 2 },
            new LineDispositionRequest { LineId = first, Accepted = 1 });

        Assert.True(original.IsSuccess);
        Assert.True(reordered.IsSuccess);
        Assert.Single(harness.Stock.Receipts);
    }

    [Fact]
    public async Task CompleteAsync_SameKeyChangedPayload_ReturnsIdempotencyConflictAsync()
    {
        var harness = new Harness();
        Guid line = harness.AddLine(Harness.QuantityVariant, 5);
        await harness.CompleteAsync(Key, new LineDispositionRequest { LineId = line, Accepted = 5 });

        Result<BatchCompletionResult> conflict = await harness.CompleteAsync(
            Key,
            new LineDispositionRequest { LineId = line, Accepted = 3, Scrap = 2, ScrapReason = "x" });

        Assert.Equal(ErrorCode.IdempotencyConflict, conflict.Error.Code);
        Assert.Single(harness.Stock.Receipts);
    }

    [Fact]
    public async Task CompleteAsync_SecondCompletionUnderDifferentKey_ReturnsBatchAlreadyCompletedAsync()
    {
        var harness = new Harness();
        harness.AddLine(Harness.QuantityVariant, 5);
        await harness.CompleteAsync(Key, harness.Accept(5));

        Result<BatchCompletionResult> second = await harness.CompleteAsync("key-2", harness.Accept(5));

        Assert.Equal(ErrorCode.BatchAlreadyCompleted, second.Error.Code);
        Assert.Single(harness.Store.Saved);
        Assert.Single(harness.Stock.Receipts);
    }

    [Fact]
    public async Task CompleteAsync_RejectedRequestRetried_ReturnsTheSameFailureWithoutRetryingAsync()
    {
        var harness = new Harness();
        Guid line = harness.AddLine(Harness.QuantityVariant, 5);
        LineDispositionRequest bad = new() { LineId = line, Accepted = 4 };
        await harness.CompleteAsync(Key, new LineDispositionRequest { LineId = line, Accepted = 5 });

        Result<BatchCompletionResult> first = await harness.CompleteAsync("key-bad", bad);
        Result<BatchCompletionResult> retry = await harness.CompleteAsync("key-bad", bad);

        Assert.Equal(ErrorCode.BatchAlreadyCompleted, first.Error.Code);
        Assert.Equal(ErrorCode.BatchAlreadyCompleted, retry.Error.Code);
    }

    [Fact]
    public async Task CompleteAsync_ReceiptFails_RollsBackTheSavedCompletionAndReturnsTheFailureAsync()
    {
        var harness = new Harness();
        harness.AddLine(Harness.SerializedVariant, 2);
        harness.Stock.Outcome = Result.Failure<Guid>(ErrorCode.ArchivedRecord, "archived");

        Result<BatchCompletionResult> result = await harness.CompleteAsync(Key, harness.Accept(2));

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        Assert.Single(harness.Store.Saved);
        Assert.Empty(harness.Store.Committed);
        Assert.Equal(["rollback"], harness.Runner.Events);
    }

    [Fact]
    public async Task CompleteAsync_SuccessfulCompletion_CommitsOnceAsync()
    {
        var harness = new Harness();
        harness.AddLine(Harness.QuantityVariant, 2);

        await harness.CompleteAsync(Key, harness.Accept(2));

        Assert.Single(harness.Store.Committed);
        Assert.Equal(["commit"], harness.Runner.Events);
    }

    [Theory]
    [InlineData(ErrorCode.BatchAlreadyCompleted)]
    [InlineData(ErrorCode.StaleVersion)]
    public async Task CompleteAsync_SaveRejected_ReturnsTheStoreFailureAndReceivesNothingAsync(ErrorCode code)
    {
        var harness = new Harness();
        harness.AddLine(Harness.QuantityVariant, 2);
        harness.Store.SaveOutcome = Result.Failure(code, "lost");

        Result<BatchCompletionResult> result = await harness.CompleteAsync(Key, harness.Accept(2));

        Assert.Equal(code, result.Error.Code);
        Assert.Empty(harness.Stock.Receipts);
        Assert.Empty(harness.Store.Committed);
    }

    [Fact]
    public async Task CompleteAsync_ArchivedVariantWithAcceptedUnits_ReturnsArchivedRecordAndChangesNothingAsync()
    {
        var harness = new Harness();
        harness.AddLine(Harness.QuantityVariant, 2);
        harness.Store.Variants[Harness.QuantityVariant] = harness.Store.Variants[Harness.QuantityVariant] with { IsActive = false };

        Result<BatchCompletionResult> result = await harness.CompleteAsync(Key, harness.Accept(2));

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task CompleteAsync_ArchivedVariantWithOnlyScrap_StillCompletesAsync()
    {
        var harness = new Harness();
        Guid line = harness.AddLine(Harness.QuantityVariant, 2);
        harness.Store.Variants[Harness.QuantityVariant] = harness.Store.Variants[Harness.QuantityVariant] with { IsActive = false };

        Result<BatchCompletionResult> result = await harness.CompleteAsync(
            Key,
            new LineDispositionRequest { LineId = line, Scrap = 2, ScrapReason = "burned" });

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Stock.Receipts);
    }

    [Fact]
    public async Task CompleteAsync_NoWorkshopLocation_ReturnsNotFoundAndChangesNothingAsync()
    {
        var harness = new Harness();
        harness.AddLine(Harness.QuantityVariant, 2);
        harness.Store.WorkshopLocationId = null;

        Result<BatchCompletionResult> result = await harness.CompleteAsync(Key, harness.Accept(2));

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task CompleteAsync_NoCareVersionInEffectYet_ReturnsValidationAndChangesNothingAsync()
    {
        var harness = new Harness();
        harness.AddLine(Harness.SerializedVariant, 1);
        harness.Store.Variants[Harness.SerializedVariant] = harness.Store.Variants[Harness.SerializedVariant] with
        {
            CareProfileVersions = [new CareProfileVersion { Id = Guid.NewGuid(), VersionNumber = 1, CreatedAtUtc = harness.Clock.GetUtcNow().AddDays(1) }],
        };

        Result<BatchCompletionResult> result = await harness.CompleteAsync(Key, harness.Accept(1));

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Saved);
    }

    [Fact]
    public async Task CompleteAsync_VariantWithoutCareProfile_CreatesPiecesWithoutAVersionAsync()
    {
        var harness = new Harness();
        harness.AddLine(Harness.SerializedVariant, 1);
        harness.Store.Variants[Harness.SerializedVariant] = harness.Store.Variants[Harness.SerializedVariant] with { CareProfileVersions = [] };

        await harness.CompleteAsync(Key, harness.Accept(1));

        Assert.Null(harness.Store.Saved.Single().Pieces.Single().CareProfileVersionId);
    }

    internal sealed class Harness
    {
        public static readonly Guid SerializedVariant = Guid.NewGuid();
        public static readonly Guid QuantityVariant = Guid.NewGuid();

        private readonly List<LineForCompletion> _lines = [];

        public Harness()
        {
            GlueUp = Guid.NewGuid();
            Cure = Guid.NewGuid();
            Sand = Guid.NewGuid();
            var snapshot = new WorkflowSnapshot(
                Guid.NewGuid(),
                "Boards",
                [
                    new WorkflowSnapshotStage(GlueUp, "Glue-up", 0, 0),
                    new WorkflowSnapshotStage(Cure, "Cure", 1, 24),
                    new WorkflowSnapshotStage(Sand, "Sand", 2, 0),
                ]);

            Clock = new FakeTimeProvider(new DateTimeOffset(2026, 5, 1, 9, 0, 0, TimeSpan.Zero));
            CareVersionInEffect = Guid.NewGuid();
            Store = new FakeCompletionStore
            {
                Batch = new BatchForCompletion
                {
                    BatchId = BatchId,
                    Status = BatchCreationPolicy.InitialBatchStatus,
                    IdempotencyCompletionToken = null,
                    RowVersion = [1],
                    WorkflowSnapshot = WorkflowSnapshotJson.Serialize(snapshot),
                    Lines = _lines,
                },
                WorkshopLocationId = Guid.NewGuid(),
            };
            Store.Variants[SerializedVariant] = new VariantForCompletion(
                SerializedVariant,
                true,
                TrackingMode.Serialized,
                [
                    new CareProfileVersion { Id = Guid.NewGuid(), VersionNumber = 1, CreatedAtUtc = Clock.GetUtcNow().AddDays(-30) },
                    new CareProfileVersion { Id = CareVersionInEffect, VersionNumber = 2, CreatedAtUtc = Clock.GetUtcNow().AddDays(-1) },
                    new CareProfileVersion { Id = Guid.NewGuid(), VersionNumber = 3, CreatedAtUtc = Clock.GetUtcNow().AddDays(1) },
                ]);
            Store.Variants[QuantityVariant] = new VariantForCompletion(QuantityVariant, true, TrackingMode.Quantity, []);
            Runner = new FakeRunner(Store);
            UseCase = new CompleteBatchUseCase(
                Store,
                Stock,
                Runner,
                new IdempotencyPipeline(IdempotencyStore),
                new GuidGenerator(),
                Clock);
        }

        public Guid BatchId { get; } = Guid.NewGuid();

        public Guid GlueUp { get; }

        public Guid Cure { get; }

        public Guid Sand { get; }

        public Guid CareVersionInEffect { get; }

        public FakeTimeProvider Clock { get; }

        public FakeCompletionStore Store { get; }

        public FakeStock Stock { get; } = new();

        public FakeRunner Runner { get; }

        public InMemoryIdempotencyStore IdempotencyStore { get; } = new();

        public CompleteBatchUseCase UseCase { get; }

        public Guid AddLine(Guid variantId, int quantity, string disposition = BatchCreationPolicy.InitialLineDisposition)
        {
            var line = new LineForCompletion
            {
                LineId = Guid.NewGuid(),
                VariantId = variantId,
                Quantity = quantity,
                CurrentStageId = GlueUp,
                Disposition = disposition,
                RowVersion = [2],
            };
            _lines.Add(line);
            return line.LineId;
        }

        // Accepts the whole quantity of every line that carries quantity.
        public LineDispositionRequest[] Accept(int expectedTotal)
        {
            LineDispositionRequest[] requests =
            [
                .. _lines
                    .Where(line => line.Disposition != LineDispositions.Split)
                    .Select(line => new LineDispositionRequest { LineId = line.LineId, Accepted = line.Quantity }),
            ];
            Assert.Equal(expectedTotal, _lines.Where(line => line.Disposition != LineDispositions.Split).Sum(line => line.Quantity));
            return requests;
        }

        public Task<Result<BatchCompletionResult>> CompleteAsync(string? key, params LineDispositionRequest[] lines) =>
            UseCase.CompleteAsync(
                new CompleteBatchRequest { BatchId = BatchId, Lines = lines },
                key,
                s_staff,
                CancellationToken.None);
    }

    internal sealed class FakeCompletionStore : IBatchCompletionStore
    {
        public BatchForCompletion? Batch { get; set; }

        public Dictionary<Guid, VariantForCompletion> Variants { get; } = [];

        public Guid? WorkshopLocationId { get; set; }

        public Result SaveOutcome { get; set; } = Result.Success();

        public List<BatchCompletionRecord> Saved { get; } = [];

        public List<BatchCompletionRecord> Committed { get; } = [];

        public Task<BatchForCompletion?> GetBatchAsync(Guid batchId, CancellationToken cancellationToken) =>
            Task.FromResult(Batch);

        public Task<IReadOnlyDictionary<Guid, VariantForCompletion>> GetVariantsAsync(
            IReadOnlyCollection<Guid> variantIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, VariantForCompletion>>(
                variantIds.Where(Variants.ContainsKey).ToDictionary(id => id, id => Variants[id]));

        public Task<Guid?> GetWorkshopLocationIdAsync(CancellationToken cancellationToken) =>
            Task.FromResult(WorkshopLocationId);

        public Task<Result> SaveCompletionAsync(BatchCompletionRecord record, CancellationToken cancellationToken)
        {
            if (SaveOutcome.IsSuccess)
            {
                Saved.Add(record);
            }

            return Task.FromResult(SaveOutcome);
        }

        public Task<BatchCompletionResult?> GetCompletionAsync(Guid batchId, CancellationToken cancellationToken)
        {
            BatchCompletionRecord? record = Committed.LastOrDefault();
            if (record is null || Batch is null)
            {
                return Task.FromResult<BatchCompletionResult?>(null);
            }

            CompletedLineResult[] lines =
            [
                .. record.Lines.Select(line =>
                {
                    LineForCompletion source = Batch.Lines.Single(candidate => candidate.LineId == line.LineId);
                    return new CompletedLineResult(
                        line.LineId,
                        source.VariantId,
                        source.Quantity,
                        line.Accepted,
                        line.Rework,
                        line.Scrap,
                        line.ReworkReturn?.StageId ?? source.CurrentStageId,
                        line.ScrapReason);
                }),
            ];
            return Task.FromResult<BatchCompletionResult?>(new BatchCompletionResult(
                batchId,
                BatchCompletionPolicy.CompletedBatchStatus,
                "etag",
                lines.Sum(line => line.AcceptedQuantity),
                lines.Sum(line => line.ReworkQuantity),
                lines.Sum(line => line.ScrapQuantity),
                lines));
        }

        // Called by the fake runner: a commit makes the saved completion durable and marks the batch completed
        // so a second attempt sees it, a rollback discards it.
        public void Commit()
        {
            Committed.AddRange(Saved.Skip(Committed.Count));
            Batch = Batch! with
            {
                Status = BatchCompletionPolicy.CompletedBatchStatus,
                IdempotencyCompletionToken = Committed.Last().CompletionToken,
            };
        }
    }

    internal sealed class FakeRunner : ITransactionRunner
    {
        private readonly FakeCompletionStore _store;

        public FakeRunner(FakeCompletionStore store) => _store = store;

        public List<string> Events { get; } = [];

        public async Task<Result<T>> RunAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken)
        {
            Result<T> result = await work(cancellationToken);
            if (result.IsSuccess)
            {
                _store.Commit();
                Events.Add("commit");
            }
            else
            {
                Events.Add("rollback");
            }

            return result;
        }
    }

    internal sealed class FakeStock : IStockCommandService
    {
        public List<ReceiveStockRequest> Receipts { get; } = [];

        public Result<Guid>? Outcome { get; set; }

        public Task<Result<Guid>> ReceiveAsync(ReceiveStockRequest request, ActorContext actor, CancellationToken cancellationToken)
        {
            Receipts.Add(request);
            return Task.FromResult(Outcome ?? Result.Success(Guid.NewGuid()));
        }

        public Task<Result<Guid>> TransferAsync(TransferStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> AdjustAsync(AdjustStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> RecordDamageOrDonationAsync(DamageOrDonationRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> RecordSaleMovementAsync(SaleMovementRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> RecordReturnAsync(ReturnMovementRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Guid>> RecordCorrectionAsync(CorrectionRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    internal sealed class GuidGenerator : IIdentifierGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }

    internal sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<string, (PayloadHash Hash, ResultRef? Result)> _records = new(StringComparer.Ordinal);

        public int BeginCount { get; private set; }

        public Task<IdempotencyOutcome> BeginAsync(
            IdempotencyKey key,
            Caller caller,
            Operation operation,
            PayloadHash payloadHash,
            CancellationToken cancellationToken)
        {
            BeginCount++;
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
