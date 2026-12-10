using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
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
    private readonly IIdentifierGenerator _ids;

    /// <summary>Creates the store over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfProductionBatchStore(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
        _ids = new GuidIdentifierGenerator();
    }

    /// <summary>Creates the store with an identifier generator for the attachment versions given to new batches.</summary>
    /// <param name="dbContext">The context.</param>
    /// <param name="ids">Creates identifiers.</param>
    public EfProductionBatchStore(PenguinPlankDbContext dbContext, IIdentifierGenerator ids)
        : this(dbContext)
    {
        ArgumentNullException.ThrowIfNull(ids);
        _ids = ids;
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
            EventId = record.EventId,
            TargetDateFromEvent = record.TargetDateFromEvent,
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

        // The batch is given the current version of every attachment that applies to it, in the same save.
        await EfProductionAttachmentStore.AddForNewBatchAsync(
            _dbContext, _ids, record.BatchId, record.RepresentativeVariantId, record.WorkflowId, record.CreatedByUserId, record.CreatedAtUtc, cancellationToken)
            .ConfigureAwait(false);
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<BatchEventFacts?> GetEventAsync(Guid eventId, CancellationToken cancellationToken)
    {
        Dictionary<Guid, BatchEventFacts> facts = await BatchEventFactsQuery
            .ReadAsync(_dbContext, [eventId], TimeZoneInfo.FindSystemTimeZoneById(PenguinPlank.Domain.Common.LocalDateConverter.BusinessTimeZoneId), cancellationToken)
            .ConfigureAwait(false);
        return facts.GetValueOrDefault(eventId);
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<Guid>> LockAndReadInProgressOrderVariantsAsync(Guid orderId, CancellationToken cancellationToken)
    {
        if (_dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The order batch lock must be taken inside a transaction.");
        }

        // An application lock owned by the transaction: it is released at commit or rollback, so a second request for
        // the same order waits here and then sees the first request's batch.
        string resource = "production-batch-order:" + orderId.ToString("N");
        await _dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"DECLARE @result int; EXEC @result = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000; IF @result < 0 THROW 51000, 'The order batch lock was not granted.', 1;",
                cancellationToken)
            .ConfigureAwait(false);

        string[] closed = [.. BatchSourceOrderPolicy.ClosedStatuses];
        List<Guid> variants = await _dbContext.ProductionBatchLines
            .AsNoTracking()
            .Where(line => _dbContext.ProductionBatches.Any(batch =>
                batch.Id == line.ProductionBatchId && batch.SourceOrderId == orderId && !closed.Contains(batch.Status)))
            .Select(line => line.VariantId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return variants.ToHashSet();
    }
}
