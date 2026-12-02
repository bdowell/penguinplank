using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Auditing;
using PenguinPlank.Infrastructure.Idempotency;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Concurrency;
using PenguinPlank.Infrastructure.Production;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="WorkflowTemplateUseCase"/> over the real <see cref="EfWorkflowStore"/>,
/// <see cref="EfWorkflowReader"/>, <see cref="EfIdempotencyStore"/>, and audit interceptor on SQL Server:
/// create replays once, stages can be omitted, reordered, and given waits, a stale edit changes nothing, and a
/// stage already referenced by history can be omitted (requirements 3.1, 3.2, 3.5).
/// </summary>
public sealed class WorkflowTemplateUseCaseIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);

    private readonly SqlServerDatabaseFixture _fixture;

    public WorkflowTemplateUseCaseIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task CreateAsync_RetryWithSameKey_CreatesOneTemplateWithOrderedStagesAsync()
    {
        string key = $"key-{Guid.NewGuid():N}";
        string name = $"Boards-{Guid.NewGuid():N}";
        CreateWorkflowRequest request = NewRequest(name);

        Result<Guid> first = await CreateAsync(key, request);
        Result<Guid> retry = await CreateAsync(key, request);

        Assert.True(first.IsSuccess);
        Assert.Equal(first.Value, retry.Value);
        WorkflowView view = await GetAsync(first.Value);
        Assert.Equal(name, view.Name);
        Assert.Equal(["Glue-up", "Cure", "Sand"], view.Stages.Select(stage => stage.Name));
        Assert.Equal([0, 1, 2], view.Stages.Select(stage => stage.SequenceOrder));
        Assert.Equal([null, 24, null], view.Stages.Select(stage => stage.ExpectedWaitHours));
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(1, await verify.ProductionWorkflows.CountAsync(workflow => workflow.Name == name));
    }

    [Fact]
    public async Task CreateAsync_Success_WritesAuditEntryWithActorAsync()
    {
        Result<Guid> result = await CreateAsync($"key-{Guid.NewGuid():N}", NewRequest($"Boards-{Guid.NewGuid():N}"));

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        AuditEntry entry = await verify.AuditEntries.SingleAsync(candidate => candidate.EntityId == result.Value);
        Assert.Equal(s_owner.UserId, entry.ActorId);
        Assert.Equal(nameof(ProductionWorkflow), entry.EntityType);
    }

    [Fact]
    public async Task UpdateAsync_OmitReorderAndAdd_RetiresOmittedStageAndKeepsIdentitiesAsync()
    {
        Guid workflowId = (await CreateAsync($"key-{Guid.NewGuid():N}", NewRequest($"Boards-{Guid.NewGuid():N}"))).Value;
        WorkflowView before = await GetAsync(workflowId);
        Guid glue = before.Stages[0].StageId;
        Guid cure = before.Stages[1].StageId;
        Guid sand = before.Stages[2].StageId;

        Result result = await UpdateAsync(
            before,
            [new(sand, "Sand", 6), new(null, "Oil", null), new(glue, "Glue-up", null)]);

        Assert.True(result.IsSuccess);
        WorkflowView after = await GetAsync(workflowId);
        Assert.Equal(["Sand", "Oil", "Glue-up"], after.Stages.Select(stage => stage.Name));
        Assert.Equal(sand, after.Stages[0].StageId);
        Assert.Equal(glue, after.Stages[2].StageId);
        Assert.Equal(6, after.Stages[0].ExpectedWaitHours);
        Assert.NotEqual(before.ETagToken, after.ETagToken);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        WorkflowStage retired = await verify.WorkflowStages.SingleAsync(stage => stage.Id == cure);
        Assert.True(retired.IsRetired);
    }

    [Fact]
    public async Task UpdateAsync_OnlyStagesChange_StillAdvancesRowVersionAsync()
    {
        Guid workflowId = (await CreateAsync($"key-{Guid.NewGuid():N}", NewRequest($"Boards-{Guid.NewGuid():N}"))).Value;
        WorkflowView before = await GetAsync(workflowId);

        Result result = await UpdateAsync(before, [new(before.Stages[0].StageId, "Renamed", null)]);

        Assert.True(result.IsSuccess);
        Assert.NotEqual(before.ETagToken, (await GetAsync(workflowId)).ETagToken);
    }

    [Fact]
    public async Task UpdateAsync_StaleToken_ReturnsStaleVersionAndLeavesTemplateUnchangedAsync()
    {
        Guid workflowId = (await CreateAsync($"key-{Guid.NewGuid():N}", NewRequest($"Boards-{Guid.NewGuid():N}"))).Value;
        WorkflowView loaded = await GetAsync(workflowId);
        Result first = await UpdateAsync(loaded, [new(loaded.Stages[0].StageId, "First edit", null)]);
        Assert.True(first.IsSuccess);

        Result stale = await UpdateAsync(loaded, [new(loaded.Stages[0].StageId, "Stale edit", null), new(null, "Extra", null)]);

        Assert.Equal(ErrorCode.StaleVersion, stale.Error.Code);
        WorkflowView after = await GetAsync(workflowId);
        Assert.Equal(["First edit"], after.Stages.Select(stage => stage.Name));
    }

    [Fact]
    public async Task UpdateAsync_OmitStageReferencedByHistory_SucceedsAndKeepsHistoryAsync()
    {
        Guid workflowId = (await CreateAsync($"key-{Guid.NewGuid():N}", NewRequest($"Boards-{Guid.NewGuid():N}"))).Value;
        WorkflowView before = await GetAsync(workflowId);
        Guid cure = before.Stages[1].StageId;
        await SeedHistoryAsync(workflowId, cure);

        Result result = await UpdateAsync(before, [new(before.Stages[0].StageId, "Glue-up", null)]);

        Assert.True(result.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.True(await verify.StageHistories.AnyAsync(history => history.WorkflowStageId == cure));
        Assert.True(await verify.WorkflowStages.AnyAsync(stage => stage.Id == cure));
    }

    [Fact]
    public async Task ListAsync_InactiveTemplate_IsHiddenUnlessRequestedAsync()
    {
        Guid workflowId = (await CreateAsync($"key-{Guid.NewGuid():N}", NewRequest($"Boards-{Guid.NewGuid():N}"))).Value;
        WorkflowView before = await GetAsync(workflowId);
        Result deactivate = await UpdateAsync(before, [new(before.Stages[0].StageId, "Glue-up", null)], activeFlag: false);
        Assert.True(deactivate.IsSuccess);

        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var reader = new EfWorkflowReader(context);
        Page<WorkflowView> active = await reader.ListAsync(new WorkflowQuery(), CancellationToken.None);
        Page<WorkflowView> all = await reader.ListAsync(new WorkflowQuery { IncludeInactive = true }, CancellationToken.None);

        Assert.DoesNotContain(active.Items, view => view.WorkflowId == workflowId);
        Assert.Contains(all.Items, view => view.WorkflowId == workflowId);
    }

    private static CreateWorkflowRequest NewRequest(string name) =>
        new()
        {
            Name = name,
            Stages =
            [
                new WorkflowStageDraft(null, "Glue-up", null),
                new WorkflowStageDraft(null, "Cure", 24),
                new WorkflowStageDraft(null, "Sand", 0),
            ],
        };

    private async Task<Result<Guid>> CreateAsync(string key, CreateWorkflowRequest request)
    {
        await using PenguinPlankDbContext context = CreateAuditedContext();
        return await CreateUseCase(context).CreateAsync(request, key, s_owner, CancellationToken.None);
    }

    private async Task<Result> UpdateAsync(
        WorkflowView loaded,
        IReadOnlyList<WorkflowStageDraft?> stages,
        bool activeFlag = true)
    {
        await using PenguinPlankDbContext context = CreateAuditedContext();
        return await CreateUseCase(context).UpdateAsync(
            new UpdateWorkflowRequest
            {
                WorkflowId = loaded.WorkflowId,
                ExpectedVersion = loaded.ETagToken,
                Name = loaded.Name,
                ActiveFlag = activeFlag,
                Stages = stages,
            },
            s_owner,
            CancellationToken.None);
    }

    private async Task<WorkflowView> GetAsync(Guid workflowId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        WorkflowView? view = await new EfWorkflowReader(context).GetAsync(workflowId, CancellationToken.None);
        return Assert.IsType<WorkflowView>(view);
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

    private static WorkflowTemplateUseCase CreateUseCase(PenguinPlankDbContext context) =>
        new(
            new EfWorkflowStore(context, new EfConcurrentUpdateExecutor(context)),
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)),
            new GuidIdentifierGenerator(),
            TimeProvider.System);

    private async Task SeedHistoryAsync(Guid workflowId, Guid stageId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var batch = new ProductionBatch
        {
            Id = Guid.NewGuid(),
            ProductionWorkflowId = workflowId,
            VariantId = Guid.NewGuid(),
            PlannedQuantity = 1,
        };
        var line = new ProductionBatchLine { Id = Guid.NewGuid(), ProductionBatchId = batch.Id, PlannedQuantity = 1 };
        context.ProductionBatches.Add(batch);
        context.ProductionBatchLines.Add(line);
        context.StageHistories.Add(new StageHistory
        {
            Id = Guid.NewGuid(),
            ProductionBatchLineId = line.Id,
            WorkflowStageId = stageId,
            EnteredAtUtc = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();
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
