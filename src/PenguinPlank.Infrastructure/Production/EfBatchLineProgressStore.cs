using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>
/// The EF Core implementation of <see cref="IBatchLineProgressStore"/>. It maps decided records onto
/// <see cref="ProductionBatchLine"/> and <see cref="StageHistory"/> rows and makes no business decision.
/// </summary>
/// <remarks>
/// A stage change or a split commits through <see cref="IConcurrentUpdateExecutor"/>, so the line update and the
/// rows added with it are one transaction guarded by the caller's row version. It never touches
/// <c>InventoryBalances</c>. It captures the scoped context, so it is registered scoped.
/// </remarks>
public sealed class EfBatchLineProgressStore : IBatchLineProgressStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IConcurrentUpdateExecutor _concurrentUpdateExecutor;

    /// <summary>Creates the store over the scoped context and the concurrency executor.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="concurrentUpdateExecutor">The optimistic-concurrency executor.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public EfBatchLineProgressStore(PenguinPlankDbContext dbContext, IConcurrentUpdateExecutor concurrentUpdateExecutor)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(concurrentUpdateExecutor);

        _dbContext = dbContext;
        _concurrentUpdateExecutor = concurrentUpdateExecutor;
    }

    /// <inheritdoc />
    public async Task<BatchLineForProgress?> GetLineAsync(Guid batchId, Guid lineId, CancellationToken cancellationToken)
    {
        return await (
                from line in _dbContext.ProductionBatchLines.AsNoTracking()
                join batch in _dbContext.ProductionBatches.AsNoTracking() on line.ProductionBatchId equals batch.Id
                where line.Id == lineId && line.ProductionBatchId == batchId
                select new BatchLineForProgress
                {
                    LineId = line.Id,
                    PlannedQuantity = line.PlannedQuantity,
                    VariantId = line.VariantId,
                    CurrentStageId = line.CurrentStageId,
                    Disposition = line.Disposition,
                    WaitUntilUtc = line.WaitUntilUtc,
                    RowVersion = line.RowVersion,
                    WorkflowSnapshot = batch.WorkflowSnapshot,
                })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<byte[]>> SaveStageChangeAsync(
        StageChangeRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        ProductionBatchLine? line = await _dbContext.ProductionBatchLines
            .SingleOrDefaultAsync(candidate => candidate.Id == record.LineId, cancellationToken)
            .ConfigureAwait(false);
        if (line is null)
        {
            return Result.Failure<byte[]>(ErrorCode.NotFound, "The batch line does not exist.");
        }

        line.CurrentStageId = record.NewStageId;
        line.WaitUntilUtc = record.WaitUntilUtc;
        line.UpdatedAtUtc = record.OccurredAtUtc;

        _dbContext.StageHistories.Add(new StageHistory
        {
            Id = record.HistoryId,
            ProductionBatchLineId = record.LineId,
            PriorStageId = record.PriorStageId,
            WorkflowStageId = record.NewStageId,
            EnteredAtUtc = record.OccurredAtUtc,
            ActorUserId = record.ActorUserId,
            EntryType = record.EntryType,
            Note = record.Note,
            Reason = record.Reason,
            CreatedAtUtc = record.OccurredAtUtc,
            UpdatedAtUtc = record.OccurredAtUtc,
        });

        Result saved = await _concurrentUpdateExecutor
            .ExecuteAsync(line, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
        return saved.IsFailure ? Result.Failure<byte[]>(saved.Error) : Result.Success(line.RowVersion);
    }

    /// <inheritdoc />
    public async Task<Result<SavedSplit>> SaveSplitAsync(
        SplitRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        ProductionBatchLine? parent = await _dbContext.ProductionBatchLines
            .SingleOrDefaultAsync(candidate => candidate.Id == record.ParentLineId, cancellationToken)
            .ConfigureAwait(false);
        if (parent is null)
        {
            return Result.Failure<SavedSplit>(ErrorCode.NotFound, "The batch line does not exist.");
        }

        parent.Disposition = LineDispositions.Split;
        parent.UpdatedAtUtc = record.OccurredAtUtc;

        ProductionBatchLine[] sublots =
        [
            .. record.Sublots.Select(sublot => new ProductionBatchLine
            {
                Id = sublot.LineId,
                ProductionBatchId = record.BatchId,
                VariantId = record.VariantId,
                PlannedQuantity = sublot.Quantity,
                CompletedQuantity = 0,
                CurrentStageId = record.CurrentStageId,
                Disposition = BatchCreationPolicy.InitialLineDisposition,
                ParentBatchLineId = record.ParentLineId,
                WaitUntilUtc = record.WaitUntilUtc,
                CreatedAtUtc = record.OccurredAtUtc,
                UpdatedAtUtc = record.OccurredAtUtc,
            }),
        ];
        _dbContext.ProductionBatchLines.AddRange(sublots);

        Result saved = await _concurrentUpdateExecutor
            .ExecuteAsync(parent, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
        return saved.IsFailure
            ? Result.Failure<SavedSplit>(saved.Error)
            : Result.Success(new SavedSplit(
                parent.RowVersion,
                sublots.ToDictionary(sublot => sublot.Id, sublot => sublot.RowVersion)));
    }
}
