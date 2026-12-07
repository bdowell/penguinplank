using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Auditing;
using PenguinPlank.Infrastructure.Idempotency;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Production;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="CreateBatchUseCase"/> over the real <see cref="EfProductionBatchStore"/>,
/// <see cref="EfIdempotencyStore"/>, and audit interceptor on SQL Server: the snapshot and initial stage are
/// stored, WIP never reaches a balance, a retry creates one batch, and a rejected request writes nothing
/// (requirements 3.3 to 3.8, 15.4).
/// </summary>
public sealed class CreateBatchUseCaseIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);

    private readonly SqlServerDatabaseFixture _fixture;

    public CreateBatchUseCaseIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task CreateAsync_ValidRequest_StoresBatchLinesSnapshotAndInitialStageAsync()
    {
        (Guid workflowId, Guid firstStageId) = await SeedWorkflowAsync();
        Guid variantA = await InsertVariantAsync(isActive: true);
        Guid variantB = await InsertVariantAsync(isActive: true);
        DateOnly target = LocalDateConverter.GetToday(TimeProvider.System, s_zone).AddDays(10);

        Result<Guid> result = await CreateAsync(
            $"key-{Guid.NewGuid():N}",
            NewRequest(workflowId, target, new BatchLineDraft(variantA, 3), new BatchLineDraft(variantB, 4)));

        Assert.True(result.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductionBatch batch = await verify.ProductionBatches.SingleAsync(candidate => candidate.Id == result.Value);
        Assert.Equal(workflowId, batch.ProductionWorkflowId);
        Assert.Equal(7, batch.PlannedQuantity);
        Assert.Equal(2, batch.Priority);
        Assert.Equal(BatchCreationPolicy.InitialBatchStatus, batch.Status);
        Assert.Equal(target, LocalDateConverter.ToLocalDate(batch.TargetDate!.Value, s_zone));
        WorkflowSnapshot snapshot = WorkflowSnapshotJson.Deserialize(batch.WorkflowSnapshot!);
        Assert.Equal(["Glue-up", "Cure", "Sand"], snapshot.Stages.Select(stage => stage.Name));
        Assert.Equal(firstStageId, snapshot.Stages[0].StageId);

        List<ProductionBatchLine> lines = await verify.ProductionBatchLines
            .Where(line => line.ProductionBatchId == result.Value)
            .OrderBy(line => line.PlannedQuantity)
            .ToListAsync();
        Assert.Equal([variantA, variantB], lines.Select(line => line.VariantId));
        Assert.All(lines, line => Assert.Equal(firstStageId, line.CurrentStageId));
        Assert.All(lines, line => Assert.Null(line.ParentBatchLineId));
        Assert.False(await verify.StageHistories.AnyAsync(history => lines.Select(line => line.Id).Contains(history.ProductionBatchLineId)));
    }

    [Fact]
    public async Task CreateAsync_ItemInProgressForTheOrder_RejectsUntilThatBatchIsCompletedAsync()
    {
        (Guid workflowId, _) = await SeedWorkflowAsync();
        Guid variant = await InsertVariantAsync(isActive: true);
        Guid other = await InsertVariantAsync(isActive: true);
        var order = new BatchSourceOrder("Faire", Guid.NewGuid(), "FA-42");
        CreateBatchRequest ForOrder(Guid variantId) => NewRequest(workflowId, null, new BatchLineDraft(variantId, 2)) with { SourceOrder = order };

        Result<Guid> first = await CreateAsync($"key-{Guid.NewGuid():N}", ForOrder(variant));
        Result<Guid> repeat = await CreateAsync($"key-{Guid.NewGuid():N}", ForOrder(variant));
        Result<Guid> otherItem = await CreateAsync($"key-{Guid.NewGuid():N}", ForOrder(other));
        Result<Guid> noOrder = await CreateAsync($"key-{Guid.NewGuid():N}", NewRequest(workflowId, null, new BatchLineDraft(variant, 2)));
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            ProductionBatch done = await context.ProductionBatches.SingleAsync(batch => batch.Id == first.Value);
            done.Status = BatchCompletionPolicy.CompletedBatchStatus;
            await context.SaveChangesAsync();
        }

        Result<Guid> afterCompletion = await CreateAsync($"key-{Guid.NewGuid():N}", ForOrder(variant));

        Assert.True(first.IsSuccess);
        Assert.Equal(ErrorCode.OrderItemInProduction, repeat.Error.Code);
        Assert.True(otherItem.IsSuccess);
        Assert.True(noOrder.IsSuccess);
        Assert.True(afterCompletion.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(3, await verify.ProductionBatches.CountAsync(batch => batch.SourceOrderId == order.OrderId));
    }

    [Fact]
    public async Task CreateAsync_SimultaneousRequestsForTheSameOrderItem_CreateOneBatchAsync()
    {
        (Guid workflowId, _) = await SeedWorkflowAsync();
        Guid variant = await InsertVariantAsync(isActive: true);
        var order = new BatchSourceOrder("Faire", Guid.NewGuid(), "FA-43");
        CreateBatchRequest request = NewRequest(workflowId, null, new BatchLineDraft(variant, 1)) with { SourceOrder = order };

        Result<Guid>[] results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => CreateAsync($"key-{Guid.NewGuid():N}", request)));

        Assert.Single(results, result => result.IsSuccess);
        Assert.All(results.Where(result => result.IsFailure), result => Assert.Equal(ErrorCode.OrderItemInProduction, result.Error.Code));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.ProductionBatches.CountAsync(batch => batch.SourceOrderId == order.OrderId));
    }

    [Fact]
    public async Task CreateAsync_ValidRequest_LeavesInventoryBalancesAndMovementsUntouchedAsync()
    {
        (Guid workflowId, _) = await SeedWorkflowAsync();
        Guid variant = await InsertVariantAsync(isActive: true);

        Result<Guid> result = await CreateAsync(
            $"key-{Guid.NewGuid():N}",
            NewRequest(workflowId, null, new BatchLineDraft(variant, 5)));

        Assert.True(result.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.InventoryBalances.AnyAsync(balance => balance.VariantId == variant));
        Assert.False(await verify.InventoryMovementLines.AnyAsync(line => line.VariantId == variant));
    }

    [Fact]
    public async Task CreateAsync_Success_WritesAuditEntryWithActorAndTimestampAsync()
    {
        (Guid workflowId, _) = await SeedWorkflowAsync();
        Guid variant = await InsertVariantAsync(isActive: true);

        Result<Guid> result = await CreateAsync(
            $"key-{Guid.NewGuid():N}",
            NewRequest(workflowId, null, new BatchLineDraft(variant, 1)));

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        AuditEntry entry = await verify.AuditEntries.SingleAsync(candidate => candidate.EntityId == result.Value);
        Assert.Equal(s_owner.UserId, entry.ActorId);
        Assert.Equal(nameof(ProductionBatch), entry.EntityType);
        ProductionBatch batch = await verify.ProductionBatches.SingleAsync(candidate => candidate.Id == result.Value);
        Assert.True(batch.CreatedAtUtc > DateTimeOffset.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task CreateAsync_RetryWithSameKey_CreatesOneBatchAsync()
    {
        (Guid workflowId, _) = await SeedWorkflowAsync();
        Guid variant = await InsertVariantAsync(isActive: true);
        string key = $"key-{Guid.NewGuid():N}";
        CreateBatchRequest request = NewRequest(workflowId, null, new BatchLineDraft(variant, 2));

        Result<Guid> first = await CreateAsync(key, request);
        Result<Guid> retry = await CreateAsync(key, request);

        Assert.Equal(first.Value, retry.Value);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.ProductionBatchLines.CountAsync(line => line.VariantId == variant));
    }

    [Fact]
    public async Task CreateAsync_ArchivedVariant_RejectsAndWritesNoBatchOrLineAsync()
    {
        (Guid workflowId, _) = await SeedWorkflowAsync();
        Guid active = await InsertVariantAsync(isActive: true);
        Guid archived = await InsertVariantAsync(isActive: false);

        Result<Guid> result = await CreateAsync(
            $"key-{Guid.NewGuid():N}",
            NewRequest(workflowId, null, new BatchLineDraft(active, 1), new BatchLineDraft(archived, 1)));

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.ProductionBatches.AnyAsync(batch => batch.ProductionWorkflowId == workflowId));
        Assert.False(await verify.ProductionBatchLines.AnyAsync(line => line.VariantId == active));
    }

    [Fact]
    public async Task CreateAsync_TargetBeforePlannedStart_RejectsAndWritesNothingAsync()
    {
        (Guid workflowId, _) = await SeedWorkflowAsync();
        Guid variant = await InsertVariantAsync(isActive: true);
        DateOnly start = LocalDateConverter.GetToday(TimeProvider.System, s_zone).AddDays(5);

        Result<Guid> result = await CreateAsync(
            $"key-{Guid.NewGuid():N}",
            NewRequest(workflowId, start.AddDays(-1), new BatchLineDraft(variant, 1)) with { PlannedStartDate = start });

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.ProductionBatches.AnyAsync(batch => batch.ProductionWorkflowId == workflowId));
    }

    [Fact]
    public async Task CreateAsync_WorkflowEditedAfterStart_LeavesStoredSnapshotUnchangedAsync()
    {
        (Guid workflowId, Guid firstStageId) = await SeedWorkflowAsync();
        Guid variant = await InsertVariantAsync(isActive: true);
        Result<Guid> created = await CreateAsync(
            $"key-{Guid.NewGuid():N}",
            NewRequest(workflowId, null, new BatchLineDraft(variant, 1)));
        string before = await ReadSnapshotAsync(created.Value);

        await using (PenguinPlankDbContext edit = _fixture.CreateContext())
        {
            ProductionWorkflow workflow = await edit.ProductionWorkflows.SingleAsync(candidate => candidate.Id == workflowId);
            workflow.Name = "Renamed";
            WorkflowStage first = await edit.WorkflowStages.SingleAsync(stage => stage.Id == firstStageId);
            first.Name = "Renamed stage";
            first.SequenceOrder = WorkflowStage.RetiredSequenceOrder;
            await edit.SaveChangesAsync();
        }

        Assert.Equal(before, await ReadSnapshotAsync(created.Value));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductionBatchLine line = await verify.ProductionBatchLines.SingleAsync(candidate => candidate.ProductionBatchId == created.Value);
        Assert.Equal(firstStageId, line.CurrentStageId);
    }

    private static CreateBatchRequest NewRequest(Guid workflowId, DateOnly? target, params BatchLineDraft[] lines) =>
        new()
        {
            WorkflowId = workflowId,
            TargetDate = target ?? LocalDateConverter.GetToday(TimeProvider.System, s_zone).AddDays(7),
            Priority = 2,
            Lines = lines,
        };

    private async Task<string> ReadSnapshotAsync(Guid batchId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        return await verify.ProductionBatches
            .Where(batch => batch.Id == batchId)
            .Select(batch => batch.WorkflowSnapshot!)
            .SingleAsync();
    }

    private async Task<Result<Guid>> CreateAsync(string key, CreateBatchRequest request)
    {
        DbContextOptions<PenguinPlankDbContext> options =
            new DbContextOptionsBuilder<PenguinPlankDbContext>()
                .UseSqlServer(_fixture.ConnectionString)
                .AddInterceptors(new AuditSaveChangesInterceptor(new FixedActorAccessor(s_owner), TimeProvider.System))
                .Options;
        await using var context = new PenguinPlankDbContext(options);
        var useCase = new CreateBatchUseCase(
            new EfProductionBatchStore(context),
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)),
            new EfTransactionRunner(context),
            new GuidIdentifierGenerator(),
            TimeProvider.System,
            s_zone);
        return await useCase.CreateAsync(request, key, s_owner, CancellationToken.None);
    }

    private async Task<(Guid WorkflowId, Guid FirstStageId)> SeedWorkflowAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Boards-{Guid.NewGuid():N}", ActiveFlag = true };
        WorkflowStage[] stages =
        [
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Cure", SequenceOrder = 1, ExpectedWaitHours = 24 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 2 },
        ];
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(stages);
        await context.SaveChangesAsync();
        return (workflow.Id, stages[0].Id);
    }

    private async Task<Guid> InsertVariantAsync(bool isActive)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = "Board",
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"SKU-{Guid.NewGuid():N}",
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = isActive,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        await context.SaveChangesAsync();
        return variant.Id;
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
