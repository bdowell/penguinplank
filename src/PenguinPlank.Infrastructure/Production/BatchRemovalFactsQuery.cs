using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>
/// Reads the facts <see cref="BatchRemovalPolicy"/> needs about one batch. Shared by the removal store, which reads them
/// under a lock before changing anything, and the batch reader, which reports whether Delete is offered.
/// </summary>
internal static class BatchRemovalFactsQuery
{
    /// <summary>Reads the facts for a batch.</summary>
    /// <param name="dbContext">The EF Core context.</param>
    /// <param name="batchId">The batch.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The facts, or <see langword="null"/> when the batch does not exist.</returns>
    public static async Task<BatchRemovalFacts?> ReadAsync(PenguinPlankDbContext dbContext, Guid batchId, CancellationToken cancellationToken)
    {
        var batch = await dbContext.ProductionBatches
            .AsNoTracking()
            .Where(candidate => candidate.Id == batchId)
            .Select(candidate => new { candidate.Status, candidate.IdempotencyCompletionToken })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (batch is null)
        {
            return null;
        }

        IQueryable<ProductionBatchLine> lines = dbContext.ProductionBatchLines
            .AsNoTracking()
            .Where(line => line.ProductionBatchId == batchId);
        string inProgress = BatchCreationPolicy.InitialLineDisposition;
        bool hasStageHistory = await dbContext.StageHistories
            .AsNoTracking()
            .AnyAsync(history => lines.Any(line => line.Id == history.ProductionBatchLineId), cancellationToken)
            .ConfigureAwait(false);
        bool hasSublots = await lines
            .AnyAsync(line => line.ParentBatchLineId != null, cancellationToken)
            .ConfigureAwait(false);
        bool hasDispositionedLines = await lines
            .AnyAsync(line => (line.Disposition != null && line.Disposition != inProgress) || line.CompletedQuantity > 0, cancellationToken)
            .ConfigureAwait(false);
        bool hasChildBatches = await dbContext.ProductionBatches
            .AsNoTracking()
            .AnyAsync(candidate => candidate.ParentBatchId == batchId, cancellationToken)
            .ConfigureAwait(false);

        bool isCompleted = batch.IdempotencyCompletionToken is not null
            || string.Equals(batch.Status, BatchCompletionPolicy.CompletedBatchStatus, StringComparison.Ordinal);
        return new BatchRemovalFacts(batch.Status, isCompleted, hasStageHistory, hasSublots, hasDispositionedLines, hasChildBatches);
    }
}
