using CsCheck;
using IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Auditing;
using PenguinPlank.Infrastructure.Idempotency;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Concurrency;
using PenguinPlank.Infrastructure.Production;
namespace IntegrationTests.Persistence;

/// <summary>
/// Property 18 (requirement 3.8): planned and in-progress work never appears in a finished-stock balance. The
/// property runs the real <see cref="CreateBatchUseCase"/> and <see cref="BatchLineProgressUseCase"/> over SQL
/// Server and the actual migrations: a batch is created with random quantity and serialized lines, a random
/// sequence of transitions, corrections and splits is applied without completing it, and after every step no
/// <c>InventoryBalances</c> row and no <c>InventoryMovementLines</c> row exists for the batch's variants. Each
/// iteration creates its own workflow and variants, so iterations cannot see each other's rows.
/// </summary>
public sealed class WorkInProgressStockPropertyTests : IClassFixture<SqlServerDatabaseFixture>
{
    private const int Iterations = 30;
    private const int StageCount = 3;
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);
    private static readonly Gen<(bool Serialized, int Quantity)[]> s_genLines =
        Gen.Select(Gen.Bool, Gen.Int[1, 12], (serialized, quantity) => (serialized, quantity)).Array[1, 3];
    private static readonly Gen<(int Kind, int LinePick, int StagePick)[]> s_genOperations =
        Gen.Select(Gen.Int[0, 2], Gen.Int[0, 20], Gen.Int[0, StageCount - 1], (kind, linePick, stagePick) => (kind, linePick, stagePick)).Array[0, 8];
    private readonly SqlServerDatabaseFixture _fixture;
    private readonly LedgerTestData _data;

    public WorkInProgressStockPropertyTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
        _data = new LedgerTestData(fixture.CreateContext);
    }

    [Fact]
    public async Task OpenBatch_AnyCreationTransitionCorrectionOrSplit_NeverWritesBalancesOrMovementLinesAsync()
    {
        await Gen.Select(s_genLines, s_genOperations, (lines, operations) => (lines, operations)).SampleAsync(
            async sample =>
            {
                (Guid workflowId, Guid[] stageIds) = await SeedWorkflowAsync();
                var variantIds = new List<Guid>();
                var drafts = new List<BatchLineDraft>();
                foreach ((bool serialized, int quantity) in sample.lines)
                {
                    Guid variantId = await _data.InsertVariantAsync(serialized ? TrackingMode.Serialized : TrackingMode.Quantity);
                    variantIds.Add(variantId);
                    drafts.Add(new BatchLineDraft(variantId, quantity));
                }

                Result<Guid> created = await CreateAsync(workflowId, drafts);
                Assert.True(created.IsSuccess);
                Guid batchId = created.Value;
                await AssertNoStockAsync(variantIds);

                List<Guid> openLines = await ReadOpenLineIdsAsync(batchId);
                foreach ((int kind, int linePick, int stagePick) in sample.operations)
                {
                    Guid lineId = openLines[linePick % openLines.Count];
                    bool split = await ApplyAsync(batchId, lineId, kind, stageIds[stagePick]);
                    if (split)
                    {
                        openLines = await ReadOpenLineIdsAsync(batchId);
                    }

                    await AssertNoStockAsync(variantIds);
                }

                await using PenguinPlankDbContext verify = _fixture.CreateContext();
                string? status = await verify.ProductionBatches.Where(batch => batch.Id == batchId).Select(batch => batch.Status).SingleAsync();
                Assert.Equal(BatchCreationPolicy.InitialBatchStatus, status);
            },
            iter: Iterations);
    }

    /// <summary>Applies one operation and returns whether it was a split that succeeded.</summary>
    private async Task<bool> ApplyAsync(Guid batchId, Guid lineId, int kind, Guid targetStageId)
    {
        await using PenguinPlankDbContext context = CreateAuditedContext();
        var store = new EfBatchLineProgressStore(context, new EfConcurrentUpdateExecutor(context));
        BatchLineForProgress? line = await store.GetLineAsync(batchId, lineId, CancellationToken.None);
        Assert.NotNull(line);
        string version = ETag.Encode(line.RowVersion!);
        var useCase = new BatchLineProgressUseCase(store, new GuidIdentifierGenerator(), TimeProvider.System);
        switch (kind)
        {
            case 0:
                await useCase.TransitionAsync(
                    new StageTransitionRequest { BatchId = batchId, LineId = lineId, ExpectedVersion = version, TargetStageId = targetStageId },
                    s_owner,
                    CancellationToken.None);
                return false;
            case 1:
                await useCase.CorrectAsync(
                    new StageCorrectionRequest
                    {
                        BatchId = batchId,
                        LineId = lineId,
                        ExpectedVersion = version,
                        TargetStageId = targetStageId,
                        Reason = "recorded at the wrong stage",
                    },
                    s_owner,
                    CancellationToken.None);
                return false;
            default:
                int[] parts = line.PlannedQuantity >= 2 ? [1, line.PlannedQuantity - 1] : [line.PlannedQuantity];
                Result<SplitLineResult> split = await useCase.SplitAsync(
                    new SplitLineRequest { BatchId = batchId, LineId = lineId, ExpectedVersion = version, Quantities = [.. parts.Select(part => (int?)part)] },
                    s_owner,
                    CancellationToken.None);
                return split.IsSuccess;
        }
    }

    private async Task AssertNoStockAsync(IReadOnlyList<Guid> variantIds)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.InventoryBalances.AnyAsync(balance => variantIds.Contains(balance.VariantId)));
        Assert.False(await verify.InventoryMovementLines.AnyAsync(line => variantIds.Contains(line.VariantId)));
    }

    private async Task<List<Guid>> ReadOpenLineIdsAsync(Guid batchId)
    {
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        return await verify.ProductionBatchLines
            .Where(line => line.ProductionBatchId == batchId && line.Disposition == BatchCreationPolicy.InitialLineDisposition)
            .Select(line => line.Id)
            .ToListAsync();
    }

    private PenguinPlankDbContext CreateAuditedContext()
    {
        DbContextOptions<PenguinPlankDbContext> options =
            new DbContextOptionsBuilder<PenguinPlankDbContext>()
                .UseSqlServer(_fixture.ConnectionString)
                .AddInterceptors(new AuditSaveChangesInterceptor(new FixedActorAccessor(s_owner), TimeProvider.System))
                .Options;
        return new PenguinPlankDbContext(options);
    }

    private async Task<Result<Guid>> CreateAsync(Guid workflowId, IReadOnlyList<BatchLineDraft> lines)
    {
        await using PenguinPlankDbContext context = CreateAuditedContext();
        var useCase = new CreateBatchUseCase(
            new EfProductionBatchStore(context),
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)),
            new EfTransactionRunner(context),
            new GuidIdentifierGenerator(),
            TimeProvider.System,
            s_zone);
        var request = new CreateBatchRequest
        {
            WorkflowId = workflowId,
            TargetDate = LocalDateConverter.GetToday(TimeProvider.System, s_zone).AddDays(7),
            Priority = 1,
            Lines = lines,
        };
        return await useCase.CreateAsync(request, $"key-{Guid.NewGuid():N}", s_owner, CancellationToken.None);
    }

    private async Task<(Guid WorkflowId, Guid[] StageIds)> SeedWorkflowAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Boards-{Guid.NewGuid():N}", ActiveFlag = true };
        WorkflowStage[] stages =
        [
            .. Enumerable.Range(0, StageCount).Select(index => new WorkflowStage
            {
                Id = Guid.NewGuid(),
                ProductionWorkflowId = workflow.Id,
                Name = $"Stage {index}",
                SequenceOrder = index,
            }),
        ];
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(stages);
        await context.SaveChangesAsync();
        return (workflow.Id, [.. stages.Select(stage => stage.Id)]);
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
