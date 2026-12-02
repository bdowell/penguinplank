using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>
/// The EF Core implementation of <see cref="IWorkflowReader"/>: parameterized, no-tracking queries that
/// materialize into Application read models, so no <c>IQueryable</c> or EF entity leaves the boundary.
/// </summary>
/// <remarks>
/// Lists order by name then identifier so pages never overlap. Omitted (retired) stages are never returned.
/// A stage with no wait is reported with a <see langword="null"/> wait.
/// </remarks>
public sealed class EfWorkflowReader : IWorkflowReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfWorkflowReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<Page<WorkflowView>> ListAsync(WorkflowQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        PageRequest page = query.Page.Normalize();

        IQueryable<ProductionWorkflow> filtered = _dbContext.ProductionWorkflows.AsNoTracking();
        if (!query.IncludeInactive)
        {
            filtered = filtered.Where(workflow => workflow.ActiveFlag);
        }

        long totalCount = await filtered.LongCountAsync(cancellationToken).ConfigureAwait(false);

        List<ProductionWorkflow> workflows = await filtered
            .OrderBy(workflow => workflow.Name)
            .ThenBy(workflow => workflow.Id)
            .Skip(page.Skip)
            .Take(page.Take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Guid[] workflowIds = [.. workflows.Select(workflow => workflow.Id)];
        List<WorkflowStage> stages = await _dbContext.WorkflowStages
            .AsNoTracking()
            .Where(stage => workflowIds.Contains(stage.ProductionWorkflowId)
                && stage.SequenceOrder != WorkflowStage.RetiredSequenceOrder)
            .OrderBy(stage => stage.SequenceOrder)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        ILookup<Guid, WorkflowStage> stagesByWorkflow = stages.ToLookup(stage => stage.ProductionWorkflowId);
        WorkflowView[] items = [.. workflows.Select(workflow => ToView(workflow, stagesByWorkflow[workflow.Id]))];

        return Page.Create(items, totalCount, page);
    }

    /// <inheritdoc />
    public async Task<WorkflowView?> GetAsync(Guid workflowId, CancellationToken cancellationToken)
    {
        ProductionWorkflow? workflow = await _dbContext.ProductionWorkflows
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == workflowId, cancellationToken)
            .ConfigureAwait(false);
        if (workflow is null)
        {
            return null;
        }

        List<WorkflowStage> stages = await _dbContext.WorkflowStages
            .AsNoTracking()
            .Where(stage => stage.ProductionWorkflowId == workflowId
                && stage.SequenceOrder != WorkflowStage.RetiredSequenceOrder)
            .OrderBy(stage => stage.SequenceOrder)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return ToView(workflow, stages);
    }

    private static WorkflowView ToView(ProductionWorkflow workflow, IEnumerable<WorkflowStage> stages) =>
        new()
        {
            WorkflowId = workflow.Id,
            Name = workflow.Name,
            Description = workflow.Description,
            ActiveFlag = workflow.ActiveFlag,
            ETagToken = ETag.Encode(workflow.RowVersion),
            Stages =
            [
                .. stages.OrderBy(stage => stage.SequenceOrder).Select(stage => new WorkflowStageView
                {
                    StageId = stage.Id,
                    Name = stage.Name,
                    SequenceOrder = stage.SequenceOrder,
                    ExpectedWaitHours = stage.ExpectedWaitHours > 0 ? stage.ExpectedWaitHours : null,
                    IsOptional = stage.IsOptional,
                }),
            ],
        };
}
