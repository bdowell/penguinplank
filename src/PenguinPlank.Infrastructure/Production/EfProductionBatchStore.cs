using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>
/// The EF Core implementation of <see cref="IProductionBatchStore"/>. It maps decided records onto
/// <see cref="ProductionBatch"/> and <see cref="ProductionBatchLine"/> rows and makes no business decision.
/// </summary>
/// <remarks>
/// A batch and its lines are added and saved together in one <c>SaveChanges</c>, which is one transaction, so a
/// failure leaves neither. The store never touches <c>InventoryBalances</c>: work in progress is not stock
/// (requirement 3.8). It captures the scoped context, so it is registered scoped.
/// </remarks>
public sealed class EfProductionBatchStore : IProductionBatchStore
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the store over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfProductionBatchStore(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<WorkflowForStart?> GetWorkflowForStartAsync(Guid workflowId, CancellationToken cancellationToken)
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
            .Where(stage => stage.ProductionWorkflowId == workflowId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new WorkflowForStart(workflow, stages);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, bool>> GetVariantActiveFlagsAsync(
        IReadOnlyCollection<Guid> variantIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variantIds);

        Guid[] ids = [.. variantIds];
        return await _dbContext.ProductVariants
            .AsNoTracking()
            .Where(variant => ids.Contains(variant.Id))
            .ToDictionaryAsync(variant => variant.Id, variant => variant.ActiveFlag, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task CreateBatchAsync(NewBatchRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        _dbContext.ProductionBatches.Add(new ProductionBatch
        {
            Id = record.BatchId,
            ProductionWorkflowId = record.WorkflowId,
            VariantId = record.RepresentativeVariantId,
            PlannedQuantity = record.PlannedQuantity,
            CompletedQuantity = 0,
            Priority = record.Priority,
            TargetDate = record.TargetDate,
            Status = record.Status,
            WorkflowSnapshot = record.WorkflowSnapshot,
            CreatedAtUtc = record.CreatedAtUtc,
            UpdatedAtUtc = record.CreatedAtUtc,
            SourceOrderChannel = record.SourceOrder?.Channel,
            SourceOrderId = record.SourceOrder?.OrderId,
            SourceOrderNumber = record.SourceOrder?.OrderNumber,
        });

        _dbContext.ProductionBatchLines.AddRange(record.Lines.Select(line => new ProductionBatchLine
        {
            Id = line.LineId,
            ProductionBatchId = record.BatchId,
            VariantId = line.VariantId,
            PlannedQuantity = line.PlannedQuantity,
            CompletedQuantity = 0,
            CurrentStageId = line.InitialStageId,
            Disposition = BatchCreationPolicy.InitialLineDisposition,
            CreatedAtUtc = record.CreatedAtUtc,
            UpdatedAtUtc = record.CreatedAtUtc,
        }));

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
