using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>
/// The EF Core implementation of <see cref="IBatchRemovalStore"/>. The caller owns the transaction; this store locks
/// the batch and its lines, reads the facts the policy needs, and applies a cancel or delete pinned to the batch
/// version the Owner saw.
/// </summary>
public sealed class EfBatchRemovalStore : IBatchRemovalStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IConcurrentUpdateExecutor _concurrentUpdateExecutor;

    /// <summary>Creates the store.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="concurrentUpdateExecutor">Saves with the If-Match version pinned.</param>
    public EfBatchRemovalStore(PenguinPlankDbContext dbContext, IConcurrentUpdateExecutor concurrentUpdateExecutor)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(concurrentUpdateExecutor);
        _dbContext = dbContext;
        _concurrentUpdateExecutor = concurrentUpdateExecutor;
    }

    /// <inheritdoc />
    public async Task<BatchRemovalFacts?> LockAndReadFactsAsync(Guid batchId, CancellationToken cancellationToken)
    {
        // Hold update locks on the batch and its lines until the transaction ends. A stage move, split or completion
        // updates one of these rows, so it waits for this cancel or delete instead of interleaving with it.
        await _dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"SELECT [Id] FROM [ProductionBatches] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {batchId}; SELECT [Id] FROM [ProductionBatchLines] WITH (UPDLOCK, HOLDLOCK) WHERE [ProductionBatchId] = {batchId};",
                cancellationToken)
            .ConfigureAwait(false);

        return await BatchRemovalFactsQuery.ReadAsync(_dbContext, batchId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result> CancelAsync(BatchCancellationRecord record, byte[] expectedRowVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        ProductionBatch? batch = await _dbContext.ProductionBatches
            .SingleOrDefaultAsync(candidate => candidate.Id == record.BatchId, cancellationToken)
            .ConfigureAwait(false);
        if (batch is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The production batch does not exist.");
        }

        batch.Status = BatchRemovalPolicy.CanceledBatchStatus;
        batch.CancelReason = record.Reason;
        batch.CanceledByUserId = record.CanceledByUserId;
        batch.CanceledAtUtc = record.CanceledAtUtc;
        batch.UpdatedAtUtc = record.CanceledAtUtc;

        string inProgress = BatchCreationPolicy.InitialLineDisposition;
        List<ProductionBatchLine> openLines = await _dbContext.ProductionBatchLines
            .Where(line => line.ProductionBatchId == record.BatchId && (line.Disposition == null || line.Disposition == inProgress))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (ProductionBatchLine line in openLines)
        {
            line.Disposition = LineDispositions.Canceled;
            line.WaitUntilUtc = null;
            line.UpdatedAtUtc = record.CanceledAtUtc;
        }

        return await _concurrentUpdateExecutor.ExecuteAsync(batch, expectedRowVersion, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result> DeleteAsync(Guid batchId, byte[] expectedRowVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        ProductionBatch? batch = await _dbContext.ProductionBatches
            .SingleOrDefaultAsync(candidate => candidate.Id == batchId, cancellationToken)
            .ConfigureAwait(false);
        if (batch is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The production batch does not exist.");
        }

        List<ProductionBatchLine> lines = await _dbContext.ProductionBatchLines
            .Where(line => line.ProductionBatchId == batchId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        _dbContext.ProductionBatchLines.RemoveRange(lines);
        _dbContext.ProductionBatches.Remove(batch);

        return await _concurrentUpdateExecutor.ExecuteAsync(batch, expectedRowVersion, cancellationToken).ConfigureAwait(false);
    }
}
