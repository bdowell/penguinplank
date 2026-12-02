using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>
/// The EF Core implementation of <see cref="IWorkflowStore"/>. It maps decided records onto
/// <see cref="ProductionWorkflow"/> and <see cref="WorkflowStage"/> rows and makes no business decision.
/// </summary>
/// <remarks>
/// An edit commits through <see cref="IConcurrentUpdateExecutor"/> so a stale <c>If-Match</c> token is refused.
/// The template row is always touched, so its <c>rowversion</c> advances even when only stages change; the stage
/// writes share that one transaction. An omitted stage is retired by setting
/// <see cref="WorkflowStage.RetiredSequenceOrder"/> and never deleted, because started batches and
/// <c>StageHistory</c> reference stage rows. The store captures the scoped context, so it is registered scoped.
/// </remarks>
public sealed class EfWorkflowStore : IWorkflowStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IConcurrentUpdateExecutor _concurrentUpdateExecutor;

    /// <summary>Creates the store over the scoped context and the concurrency executor.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="concurrentUpdateExecutor">The optimistic-concurrency executor.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public EfWorkflowStore(PenguinPlankDbContext dbContext, IConcurrentUpdateExecutor concurrentUpdateExecutor)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(concurrentUpdateExecutor);

        _dbContext = dbContext;
        _concurrentUpdateExecutor = concurrentUpdateExecutor;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<Guid>?> GetActiveStageIdsAsync(
        Guid workflowId,
        CancellationToken cancellationToken)
    {
        bool exists = await _dbContext.ProductionWorkflows
            .AsNoTracking()
            .AnyAsync(workflow => workflow.Id == workflowId, cancellationToken)
            .ConfigureAwait(false);
        if (!exists)
        {
            return null;
        }

        return await _dbContext.WorkflowStages
            .AsNoTracking()
            .Where(stage => stage.ProductionWorkflowId == workflowId
                && stage.SequenceOrder != WorkflowStage.RetiredSequenceOrder)
            .Select(stage => stage.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task InsertAsync(NewWorkflowRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        _dbContext.ProductionWorkflows.Add(new ProductionWorkflow
        {
            Id = record.WorkflowId,
            Name = record.Name,
            Description = record.Description,
            ActiveFlag = true,
            CreatedAtUtc = record.CreatedAtUtc,
            UpdatedAtUtc = record.CreatedAtUtc,
        });

        _dbContext.WorkflowStages.AddRange(record.Stages.Select(stage => new WorkflowStage
        {
            Id = stage.StageId,
            ProductionWorkflowId = record.WorkflowId,
            Name = stage.Name,
            SequenceOrder = stage.SequenceOrder,
            ExpectedWaitHours = stage.ExpectedWaitHours,
            IsOptional = stage.IsOptional,
            CreatedAtUtc = record.CreatedAtUtc,
            UpdatedAtUtc = record.CreatedAtUtc,
        }));

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result> SaveEditAsync(
        WorkflowEditRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        ProductionWorkflow? workflow = await _dbContext.ProductionWorkflows
            .SingleOrDefaultAsync(candidate => candidate.Id == record.WorkflowId, cancellationToken)
            .ConfigureAwait(false);
        if (workflow is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The workflow does not exist.");
        }

        Dictionary<Guid, WorkflowStage> existing = await _dbContext.WorkflowStages
            .Where(stage => stage.ProductionWorkflowId == record.WorkflowId)
            .ToDictionaryAsync(stage => stage.Id, cancellationToken)
            .ConfigureAwait(false);

        // Resolve every stage before changing any, so a bad reference leaves nothing half applied.
        bool referencesUnknownStage = record.Stages.Any(stage => !stage.IsNew && !existing.ContainsKey(stage.StageId))
            || record.RetiredStageIds.Any(stageId => !existing.ContainsKey(stageId));
        if (referencesUnknownStage)
        {
            return Result.Failure(ErrorCode.Validation, "The edit names a stage that is not part of this workflow.");
        }

        workflow.Name = record.Name;
        workflow.Description = record.Description;
        workflow.ActiveFlag = record.ActiveFlag;
        workflow.UpdatedAtUtc = record.UpdatedAtUtc;

        foreach (Guid retiredId in record.RetiredStageIds)
        {
            WorkflowStage retired = existing[retiredId];
            retired.SequenceOrder = WorkflowStage.RetiredSequenceOrder;
            retired.UpdatedAtUtc = record.UpdatedAtUtc;
        }

        foreach (WorkflowStageWrite write in record.Stages)
        {
            if (write.IsNew)
            {
                _dbContext.WorkflowStages.Add(new WorkflowStage
                {
                    Id = write.StageId,
                    ProductionWorkflowId = record.WorkflowId,
                    Name = write.Name,
                    SequenceOrder = write.SequenceOrder,
                    ExpectedWaitHours = write.ExpectedWaitHours,
                    IsOptional = write.IsOptional,
                    CreatedAtUtc = record.UpdatedAtUtc,
                    UpdatedAtUtc = record.UpdatedAtUtc,
                });
                continue;
            }

            WorkflowStage stage = existing[write.StageId];
            stage.Name = write.Name;
            stage.SequenceOrder = write.SequenceOrder;
            stage.ExpectedWaitHours = write.ExpectedWaitHours;
            stage.IsOptional = write.IsOptional;
            stage.UpdatedAtUtc = record.UpdatedAtUtc;
        }

        return await _concurrentUpdateExecutor
            .ExecuteAsync(workflow, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
    }
}
