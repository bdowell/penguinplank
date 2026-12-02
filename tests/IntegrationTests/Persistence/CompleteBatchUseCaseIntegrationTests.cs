using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Auditing;
using PenguinPlank.Infrastructure.Idempotency;
using PenguinPlank.Infrastructure.Inventory;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;
using PenguinPlank.Infrastructure.Production;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="CompleteBatchUseCase"/> over the real stores, stock command service,
/// transaction runner, idempotency store, and audit interceptor on SQL Server: pieces and receipts are created
/// once, a retry has no second effect, a second key is refused, and a failure after a partial write rolls
/// everything back (requirements 5.1 to 5.14).
/// </summary>
public sealed class CompleteBatchUseCaseIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;

    private readonly SqlServerDatabaseFixture _fixture;

    public CompleteBatchUseCaseIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task CompleteAsync_SerializedAccepted_CreatesDraftPiecesWithCareVersionAndOneReceiptAsync()
    {
        Seed seed = await SeedAsync((TrackingMode.Serialized, 3));

        Result<BatchCompletionResult> result = await CompleteAsync(NewKey(), seed, seed.Accept(0, 3));

        Assert.True(result.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        List<ProductPiece> pieces = await verify.ProductPieces.Where(piece => piece.VariantId == seed.Variants[0]).ToListAsync();
        Assert.Equal(3, pieces.Count);
        Assert.All(pieces, piece =>
        {
            Assert.Equal(seed.CareVersionInEffect, piece.CareProfileVersionId);
            Assert.Equal(PublicationState.Draft, piece.PublicationState);
            Assert.Equal(s_workshop, piece.CurrentLocationId);
            Assert.Equal(seed.Lines[0], piece.ProductionBatchLineId);
            Assert.Null(piece.Story);
        });
        InventoryMovement movement = await verify.InventoryMovements.SingleAsync(candidate => candidate.Reason!.Contains(seed.BatchId.ToString("D")));
        Assert.Equal(nameof(MovementType.Receipt), movement.MovementType);
        Assert.Equal(s_workshop, movement.DestinationLocationId);
        List<InventoryMovementLine> lines = await verify.InventoryMovementLines.Where(line => line.InventoryMovementId == movement.Id).ToListAsync();
        Assert.Equal(3, lines.Count);
        Assert.Equal(pieces.Select(piece => piece.Id).Order(), lines.Select(line => line.PieceId!.Value).Order());
        Assert.Equal(3, await BalanceAsync(verify, seed.Variants[0]));
        ProductionBatch batch = await verify.ProductionBatches.SingleAsync(candidate => candidate.Id == seed.BatchId);
        Assert.Equal(BatchCompletionPolicy.CompletedBatchStatus, batch.Status);
        Assert.NotNull(batch.IdempotencyCompletionToken);
        Assert.Equal(3, batch.CompletedQuantity);
    }

    [Fact]
    public async Task CompleteAsync_QuantityTrackedAccepted_RecordsOneReceiptLineForTheAcceptedQuantityAsync()
    {
        Seed seed = await SeedAsync((TrackingMode.Quantity, 9));

        Result<BatchCompletionResult> result = await CompleteAsync(NewKey(), seed, seed.Accept(0, 9));

        Assert.True(result.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        InventoryMovementLine line = await verify.InventoryMovementLines.SingleAsync(candidate => candidate.VariantId == seed.Variants[0]);
        Assert.Equal(9, line.Quantity);
        Assert.Null(line.PieceId);
        Assert.Equal(9, await BalanceAsync(verify, seed.Variants[0]));
        Assert.False(await verify.ProductPieces.AnyAsync(piece => piece.VariantId == seed.Variants[0]));
    }

    [Fact]
    public async Task CompleteAsync_MixedOutput_StocksOnlyAcceptedAndRecordsReworkAndScrapAsync()
    {
        Seed seed = await SeedAsync((TrackingMode.Serialized, 10));

        Result<BatchCompletionResult> result = await CompleteAsync(
            NewKey(),
            seed,
            new LineDispositionRequest
            {
                LineId = seed.Lines[0],
                Accepted = 5,
                Rework = 3,
                Scrap = 2,
                ReworkStageId = seed.Sand,
                ScrapReason = "Cracked glue line",
            });

        Assert.True(result.IsSuccess);
        Assert.Equal((5, 3, 2), (result.Value.AcceptedQuantity, result.Value.ReworkQuantity, result.Value.ScrapQuantity));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(5, await verify.ProductPieces.CountAsync(piece => piece.VariantId == seed.Variants[0]));
        Assert.Equal(5, await BalanceAsync(verify, seed.Variants[0]));
        ProductionBatchLine line = await verify.ProductionBatchLines.SingleAsync(candidate => candidate.Id == seed.Lines[0]);
        Assert.Equal(LineDispositions.Completed, line.Disposition);
        Assert.Equal((5, 3, 2), (line.CompletedQuantity, line.ReworkQuantity, line.ScrapQuantity));
        Assert.Equal("Cracked glue line", line.ScrapReason);
        Assert.Equal(s_staff.UserId, line.ScrapRecordedByUserId);
        Assert.NotNull(line.ScrapRecordedAtUtc);
        Assert.Equal(seed.Sand, line.CurrentStageId);
        StageHistory history = await verify.StageHistories.SingleAsync(candidate => candidate.ProductionBatchLineId == line.Id);
        Assert.Equal(seed.GlueUp, history.PriorStageId);
        Assert.Equal(seed.Sand, history.WorkflowStageId);
        Assert.Equal(s_staff.UserId, history.ActorUserId);
        Assert.Equal(BatchCompletionPolicy.ReworkHistoryDisposition, history.Disposition);
    }

    [Fact]
    public async Task CompleteAsync_OnlyReworkAndScrap_CreatesNoPieceMovementOrBalanceAsync()
    {
        Seed seed = await SeedAsync((TrackingMode.Serialized, 4));

        Result<BatchCompletionResult> result = await CompleteAsync(
            NewKey(),
            seed,
            new LineDispositionRequest { LineId = seed.Lines[0], Rework = 2, Scrap = 2, ReworkStageId = seed.GlueUp, ScrapReason = "warped" });

        Assert.True(result.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.ProductPieces.AnyAsync(piece => piece.VariantId == seed.Variants[0]));
        Assert.False(await verify.InventoryMovementLines.AnyAsync(line => line.VariantId == seed.Variants[0]));
        Assert.False(await verify.InventoryBalances.AnyAsync(balance => balance.VariantId == seed.Variants[0]));
    }

    [Fact]
    public async Task CompleteAsync_SplitParent_CompletesThroughSublotsOnlyAsync()
    {
        Seed seed = await SeedAsync((TrackingMode.Quantity, 10));
        Guid first = await AddSublotAsync(seed, 4);
        Guid second = await AddSublotAsync(seed, 6);

        Result<BatchCompletionResult> result = await CompleteAsync(
            NewKey(),
            seed,
            new LineDispositionRequest { LineId = first, Accepted = 4 },
            new LineDispositionRequest { LineId = second, Accepted = 6 });

        Assert.True(result.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(10, await BalanceAsync(verify, seed.Variants[0]));
        Assert.Equal(LineDispositions.Split, (await verify.ProductionBatchLines.SingleAsync(line => line.Id == seed.Lines[0])).Disposition);
    }

    [Fact]
    public async Task CompleteAsync_RetryWithSameKey_ReplaysWithoutSecondPiecesMovementOrBalanceAsync()
    {
        Seed seed = await SeedAsync((TrackingMode.Serialized, 2));
        string key = NewKey();

        Result<BatchCompletionResult> first = await CompleteAsync(key, seed, seed.Accept(0, 2));
        Result<BatchCompletionResult> retry = await CompleteAsync(key, seed, seed.Accept(0, 2));

        Assert.True(first.IsSuccess);
        Assert.True(retry.IsSuccess);
        Assert.Equal(first.Value.BatchId, retry.Value.BatchId);
        Assert.Equal(first.Value.ETag, retry.Value.ETag);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(2, await verify.ProductPieces.CountAsync(piece => piece.VariantId == seed.Variants[0]));
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(movement => movement.Reason!.Contains(seed.BatchId.ToString("D"))));
        Assert.Equal(2, await BalanceAsync(verify, seed.Variants[0]));
    }

    [Fact]
    public async Task CompleteAsync_SecondKey_ReturnsBatchAlreadyCompletedAndLeavesStockAndPiecesUnchangedAsync()
    {
        Seed seed = await SeedAsync((TrackingMode.Serialized, 2));
        await CompleteAsync(NewKey(), seed, seed.Accept(0, 2));

        Result<BatchCompletionResult> second = await CompleteAsync(NewKey(), seed, seed.Accept(0, 2));

        Assert.Equal(ErrorCode.BatchAlreadyCompleted, second.Error.Code);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(2, await verify.ProductPieces.CountAsync(piece => piece.VariantId == seed.Variants[0]));
        Assert.Equal(2, await BalanceAsync(verify, seed.Variants[0]));
    }

    [Fact]
    public async Task CompleteAsync_ReceiptFailsAfterPiecesWereSaved_RollsBackEverythingAndAllowsACorrectedRetryAsync()
    {
        Seed seed = await SeedAsync((TrackingMode.Serialized, 3));
        Result<BatchCompletionResult> failed = await CompleteAsync(
            NewKey(),
            seed,
            failAfterReceipt: true,
            seed.Accept(0, 3));

        Assert.Equal(ErrorCode.StaleVersion, failed.Error.Code);
        await using (PenguinPlankDbContext verify = _fixture.CreateContext())
        {
            Assert.False(await verify.ProductPieces.AnyAsync(piece => piece.VariantId == seed.Variants[0]));
            Assert.False(await verify.InventoryMovementLines.AnyAsync(line => line.VariantId == seed.Variants[0]));
            Assert.False(await verify.InventoryBalances.AnyAsync(balance => balance.VariantId == seed.Variants[0]));
            ProductionBatch batch = await verify.ProductionBatches.SingleAsync(candidate => candidate.Id == seed.BatchId);
            Assert.Null(batch.IdempotencyCompletionToken);
            Assert.Equal(BatchCreationPolicy.InitialBatchStatus, batch.Status);
            ProductionBatchLine line = await verify.ProductionBatchLines.SingleAsync(candidate => candidate.Id == seed.Lines[0]);
            Assert.Equal(BatchCreationPolicy.InitialLineDisposition, line.Disposition);
            Assert.Equal(0, line.CompletedQuantity);
        }

        Result<BatchCompletionResult> corrected = await CompleteAsync(NewKey(), seed, seed.Accept(0, 3));

        Assert.True(corrected.IsSuccess);
        await using PenguinPlankDbContext after = _fixture.CreateContext();
        Assert.Equal(3, await after.ProductPieces.CountAsync(piece => piece.VariantId == seed.Variants[0]));
        Assert.Equal(3, await BalanceAsync(after, seed.Variants[0]));
    }

    [Fact]
    public async Task CompleteAsync_RolledBackCompletionRetriedWithSameKey_ReturnsTheRecordedFailureAndWritesNothingAsync()
    {
        Seed seed = await SeedAsync((TrackingMode.Quantity, 3));
        string key = NewKey();
        await CompleteAsync(key, seed, failAfterReceipt: true, seed.Accept(0, 3));

        Result<BatchCompletionResult> retry = await CompleteAsync(key, seed, seed.Accept(0, 3));

        Assert.Equal(ErrorCode.StaleVersion, retry.Error.Code);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.InventoryMovementLines.AnyAsync(line => line.VariantId == seed.Variants[0]));
    }

    [Fact]
    public async Task CompleteAsync_DispositionDoesNotSum_RejectsAndWritesNothingAsync()
    {
        Seed seed = await SeedAsync((TrackingMode.Serialized, 4));

        Result<BatchCompletionResult> result = await CompleteAsync(
            NewKey(),
            seed,
            new LineDispositionRequest { LineId = seed.Lines[0], Accepted = 3 });

        Assert.Equal(ErrorCode.DispositionIncomplete, result.Error.Code);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.ProductPieces.AnyAsync(piece => piece.VariantId == seed.Variants[0]));
        Assert.Null((await verify.ProductionBatches.SingleAsync(batch => batch.Id == seed.BatchId)).IdempotencyCompletionToken);
    }

    [Fact]
    public async Task CompleteAsync_Success_AuditsTheBatchCompletionWithTheActorAsync()
    {
        Seed seed = await SeedAsync((TrackingMode.Quantity, 1));

        await CompleteAsync(NewKey(), seed, seed.Accept(0, 1));

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        List<AuditEntry> entries = await verify.AuditEntries
            .Where(entry => entry.EntityId == seed.BatchId && entry.EntityType == nameof(ProductionBatch))
            .ToListAsync();
        Assert.NotEmpty(entries);
        Assert.All(entries, entry => Assert.Equal(s_staff.UserId, entry.ActorId));
    }

    private static string NewKey() => $"key-{Guid.NewGuid():N}";

    private static Task<int> BalanceAsync(PenguinPlankDbContext context, Guid variantId) =>
        context.InventoryBalances
            .Where(balance => balance.VariantId == variantId && balance.LocationId == s_workshop)
            .Select(balance => balance.Quantity)
            .SingleAsync();

    private Task<Result<BatchCompletionResult>> CompleteAsync(string key, Seed seed, params LineDispositionRequest[] lines) =>
        CompleteAsync(key, seed, failAfterReceipt: false, lines);

    private async Task<Result<BatchCompletionResult>> CompleteAsync(
        string key,
        Seed seed,
        bool failAfterReceipt,
        params LineDispositionRequest[] lines)
    {
        DbContextOptions<PenguinPlankDbContext> options =
            new DbContextOptionsBuilder<PenguinPlankDbContext>()
                .UseSqlServer(_fixture.ConnectionString)
                .AddInterceptors(new AuditSaveChangesInterceptor(new FixedActorAccessor(s_staff), TimeProvider.System))
                .Options;
        await using var context = new PenguinPlankDbContext(options);
        var runner = new EfTransactionRunner(context);
        var generator = new GuidIdentifierGenerator();
        IStockCommandService stock = new EfStockCommandService(context, runner, generator, TimeProvider.System);
        if (failAfterReceipt)
        {
            stock = new FailingAfterReceiptStockService(stock);
        }

        var useCase = new CompleteBatchUseCase(
            new EfBatchCompletionStore(context),
            stock,
            runner,
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)),
            generator,
            TimeProvider.System);
        return await useCase.CompleteAsync(
            new CompleteBatchRequest { BatchId = seed.BatchId, Lines = lines },
            key,
            s_staff,
            CancellationToken.None);
    }

    private async Task<Guid> AddSublotAsync(Seed seed, int quantity)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        ProductionBatchLine parent = await context.ProductionBatchLines.SingleAsync(line => line.Id == seed.Lines[0]);
        parent.Disposition = LineDispositions.Split;
        var sublot = new ProductionBatchLine
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = seed.BatchId,
            VariantId = parent.VariantId,
            PlannedQuantity = quantity,
            CurrentStageId = seed.GlueUp,
            Disposition = BatchCreationPolicy.InitialLineDisposition,
            ParentBatchLineId = parent.Id,
        };
        context.ProductionBatchLines.Add(sublot);
        await context.SaveChangesAsync();
        return sublot.Id;
    }

    private async Task<Seed> SeedAsync(params (TrackingMode Mode, int Quantity)[] lines)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();

        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Boards-{Guid.NewGuid():N}", ActiveFlag = true };
        WorkflowStage[] stages =
        [
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 1 },
        ];
        WorkflowSnapshot snapshot = WorkflowSnapshotPolicy.Capture(workflow, stages);

        var careProfile = new CareProfile { Id = Guid.NewGuid(), Name = $"Care {Guid.NewGuid():N}", ActiveFlag = true };
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var oldVersion = new CareProfileVersion
        {
            Id = Guid.NewGuid(),
            CareProfileId = careProfile.Id,
            VersionNumber = 1,
            Guidance = "Old guidance.",
            CreatedAtUtc = now.AddDays(-10),
        };
        var currentVersion = new CareProfileVersion
        {
            Id = Guid.NewGuid(),
            CareProfileId = careProfile.Id,
            VersionNumber = 2,
            Guidance = "Current guidance.",
            CreatedAtUtc = now.AddDays(-1),
        };

        var product = new Product { Id = Guid.NewGuid(), Name = "Board", PublicationState = PublicationState.Draft, ActiveFlag = true };
        var variants = new List<ProductVariant>();
        foreach ((TrackingMode mode, _) in lines)
        {
            variants.Add(new ProductVariant
            {
                Id = Guid.NewGuid(),
                ProductId = product.Id,
                Sku = $"SKU-{Guid.NewGuid():N}",
                TrackingMode = mode,
                UnitOfMeasure = "each",
                CareProfileId = careProfile.Id,
                ActiveFlag = true,
            });
        }

        var batch = new ProductionBatch
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflow.Id,
            VariantId = variants[0].Id,
            PlannedQuantity = lines.Sum(line => line.Quantity),
            Status = BatchCreationPolicy.InitialBatchStatus,
            WorkflowSnapshot = WorkflowSnapshotJson.Serialize(snapshot),
        };
        ProductionBatchLine[] batchLines =
        [
            .. lines.Select((line, index) => new ProductionBatchLine
            {
                Id = Guid.NewGuid(),
                ProductionBatchId = batch.Id,
                VariantId = variants[index].Id,
                PlannedQuantity = line.Quantity,
                CurrentStageId = stages[0].Id,
                Disposition = BatchCreationPolicy.InitialLineDisposition,
            }),
        ];

        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(stages);
        context.CareProfiles.Add(careProfile);
        context.CareProfileVersions.AddRange(oldVersion, currentVersion);
        context.Products.Add(product);
        context.ProductVariants.AddRange(variants);
        context.ProductionBatches.Add(batch);
        context.ProductionBatchLines.AddRange(batchLines);
        await context.SaveChangesAsync();

        return new Seed(
            batch.Id,
            [.. batchLines.Select(line => line.Id)],
            [.. variants.Select(variant => variant.Id)],
            stages[0].Id,
            stages[1].Id,
            currentVersion.Id);
    }

    private sealed record Seed(
        Guid BatchId,
        IReadOnlyList<Guid> Lines,
        IReadOnlyList<Guid> Variants,
        Guid GlueUp,
        Guid Sand,
        Guid CareVersionInEffect)
    {
        // Accepts the whole quantity of one seeded line.
        public LineDispositionRequest Accept(int index, int quantity) =>
            new() { LineId = Lines[index], Accepted = quantity };
    }

    // Runs the real receipt, so movements, lines, balances and piece locations are written inside the open
    // transaction, and then reports a failure: the partial write must not survive.
    private sealed class FailingAfterReceiptStockService : IStockCommandService
    {
        private readonly IStockCommandService _inner;

        public FailingAfterReceiptStockService(IStockCommandService inner) => _inner = inner;

        public async Task<Result<Guid>> ReceiveAsync(ReceiveStockRequest request, ActorContext actor, CancellationToken cancellationToken)
        {
            Result<Guid> real = await _inner.ReceiveAsync(request, actor, cancellationToken);
            return real.IsFailure
                ? real
                : Result.Failure<Guid>(ErrorCode.StaleVersion, "Simulated failure after the receipt was written.");
        }

        public Task<Result<Guid>> TransferAsync(TransferStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            _inner.TransferAsync(request, actor, cancellationToken);

        public Task<Result<Guid>> AdjustAsync(AdjustStockRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            _inner.AdjustAsync(request, actor, cancellationToken);

        public Task<Result<Guid>> RecordDamageOrDonationAsync(DamageOrDonationRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            _inner.RecordDamageOrDonationAsync(request, actor, cancellationToken);

        public Task<Result<Guid>> RecordSaleMovementAsync(SaleMovementRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            _inner.RecordSaleMovementAsync(request, actor, cancellationToken);

        public Task<Result<Guid>> RecordReturnAsync(ReturnMovementRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            _inner.RecordReturnAsync(request, actor, cancellationToken);

        public Task<Result<Guid>> RecordCorrectionAsync(CorrectionRequest request, ActorContext actor, CancellationToken cancellationToken) =>
            _inner.RecordCorrectionAsync(request, actor, cancellationToken);
    }

    private sealed class FixedActorAccessor : IActorContextAccessor
    {
        public FixedActorAccessor(ActorContext actor)
        {
            Current = actor;
        }

        public ActorContext? Current { get; private set; }

        public void SetCurrent(ActorContext actor)
        {
            ArgumentNullException.ThrowIfNull(actor);
            Current = actor;
        }
    }
}
