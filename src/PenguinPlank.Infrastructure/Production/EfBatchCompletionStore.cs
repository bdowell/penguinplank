using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>
/// The EF Core implementation of <see cref="IBatchCompletionStore"/>. It maps a decided completion onto
/// <see cref="ProductionBatch"/>, <see cref="ProductionBatchLine"/>, <see cref="StageHistory"/> and
/// <see cref="ProductPiece"/> rows and makes no business decision.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="SaveCompletionAsync"/> is one <c>SaveChanges</c>, so it is one transaction on its own, and it joins
/// the transaction the use case owns. Every changed batch and line row is saved against the row version the use
/// case read, so a completion or a stage change that raced this one is refused rather than overwritten.
/// </para>
/// <para>
/// It never touches <c>InventoryBalances</c>: accepted output reaches stock only through the stock command
/// service. It captures the scoped context, so it is registered scoped.
/// </para>
/// </remarks>
public sealed class EfBatchCompletionStore : IBatchCompletionStore
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the store over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfBatchCompletionStore(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<BatchForCompletion?> GetBatchAsync(Guid batchId, CancellationToken cancellationToken)
    {
        ProductionBatch? batch = await _dbContext.ProductionBatches
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == batchId, cancellationToken)
            .ConfigureAwait(false);
        if (batch is null)
        {
            return null;
        }

        List<LineForCompletion> lines = await _dbContext.ProductionBatchLines
            .AsNoTracking()
            .Where(line => line.ProductionBatchId == batchId)
            .OrderBy(line => line.CreatedAtUtc)
            .ThenBy(line => line.Id)
            .Select(line => new LineForCompletion
            {
                LineId = line.Id,
                VariantId = line.VariantId,
                Quantity = line.PlannedQuantity,
                CurrentStageId = line.CurrentStageId,
                Disposition = line.Disposition,
                RowVersion = line.RowVersion,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new BatchForCompletion
        {
            BatchId = batch.Id,
            Status = batch.Status,
            IdempotencyCompletionToken = batch.IdempotencyCompletionToken,
            RowVersion = batch.RowVersion,
            WorkflowSnapshot = batch.WorkflowSnapshot,
            Lines = lines,
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, VariantForCompletion>> GetVariantsAsync(
        IReadOnlyCollection<Guid> variantIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variantIds);

        Guid[] ids = [.. variantIds];
        var variants = await _dbContext.ProductVariants
            .AsNoTracking()
            .Where(variant => ids.Contains(variant.Id))
            .Select(variant => new { variant.Id, variant.ActiveFlag, variant.TrackingMode, variant.CareProfileId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Filtered to variants with a care profile in the same expression.
        Guid[] careProfileIds = [.. variants.Where(variant => variant.CareProfileId != null).Select(variant => variant.CareProfileId!.Value).Distinct()];
        ILookup<Guid, CareProfileVersion> versionsByProfile = careProfileIds.Length == 0
            ? Enumerable.Empty<CareProfileVersion>().ToLookup(version => version.CareProfileId)
            : (await _dbContext.CareProfileVersions
                .AsNoTracking()
                .Where(version => careProfileIds.Contains(version.CareProfileId))
                .OrderBy(version => version.VersionNumber)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToLookup(version => version.CareProfileId);

        return variants.ToDictionary(
            variant => variant.Id,
            variant => new VariantForCompletion(
                variant.Id,
                variant.ActiveFlag,
                variant.TrackingMode,
                variant.CareProfileId is Guid careProfileId ? [.. versionsByProfile[careProfileId]] : []));
    }

    /// <inheritdoc />
    public async Task<Guid?> GetWorkshopLocationIdAsync(CancellationToken cancellationToken)
    {
        return await _dbContext.Locations
            .AsNoTracking()
            .Where(location => location.Type == LocationType.Workshop && location.ActiveFlag)
            .OrderBy(location => location.CreatedAtUtc)
            .ThenBy(location => location.Id)
            .Select(location => (Guid?)location.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result> SaveCompletionAsync(BatchCompletionRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        // Take the batch row's update lock before anything else is read or written, so two completions that
        // race (under different keys) queue here instead of locking rows in opposite orders and deadlocking.
        // The one that waits then reads the committed state below and is refused.
        await _dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"SELECT [Id] FROM [ProductionBatches] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {record.BatchId}",
                cancellationToken)
            .ConfigureAwait(false);

        ProductionBatch? batch = await _dbContext.ProductionBatches
            .SingleOrDefaultAsync(candidate => candidate.Id == record.BatchId, cancellationToken)
            .ConfigureAwait(false);
        if (batch is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The production batch does not exist.");
        }

        if (batch.IdempotencyCompletionToken is not null)
        {
            return Result.Failure(ErrorCode.BatchAlreadyCompleted, "The production batch is already completed.");
        }

        Guid[] lineIds = [.. record.Lines.Select(line => line.LineId)];
        Dictionary<Guid, ProductionBatchLine> lines = await _dbContext.ProductionBatchLines
            .Where(line => line.ProductionBatchId == record.BatchId && lineIds.Contains(line.Id))
            .ToDictionaryAsync(line => line.Id, cancellationToken)
            .ConfigureAwait(false);

        foreach (CompletedLineRecord decided in record.Lines)
        {
            if (!lines.TryGetValue(decided.LineId, out ProductionBatchLine? line))
            {
                return Result.Failure(ErrorCode.NotFound, "The batch line does not exist.");
            }

            ApplyLine(line, decided, record);
        }

        batch.Status = BatchCompletionPolicy.CompletedBatchStatus;
        batch.CompletedQuantity = record.Lines.Sum(line => line.Accepted);
        batch.IdempotencyCompletionToken = record.CompletionToken;
        batch.UpdatedAtUtc = record.CompletedAtUtc;

        // Each saved row is pinned to the row version the decision was based on.
        _dbContext.Entry(batch).Property(candidate => candidate.RowVersion).OriginalValue = record.BatchRowVersion;

        _dbContext.ProductPieces.AddRange(record.Pieces.Select(piece => new ProductPiece
        {
            Id = piece.PieceId,
            VariantId = piece.VariantId,
            ProductionBatchLineId = piece.LineId,
            ProductionDate = record.CompletedAtUtc,
            CareProfileVersionId = piece.CareProfileVersionId,
            PublicationState = PublicationPolicy.InitialState,
            ActiveFlag = true,
            CreatedAtUtc = record.CompletedAtUtc,
            UpdatedAtUtc = record.CompletedAtUtc,
        }));

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The row moved on since it was read. The use case's transaction rolls back this attempt; drop the
            // pending changes so nothing stale is written, then tell a lost completion race from a stale line.
            _dbContext.ChangeTracker.Clear();
            bool completedByOther = await _dbContext.ProductionBatches
                .AsNoTracking()
                .AnyAsync(
                    candidate => candidate.Id == record.BatchId && candidate.IdempotencyCompletionToken != null,
                    cancellationToken)
                .ConfigureAwait(false);
            return completedByOther
                ? Result.Failure(ErrorCode.BatchAlreadyCompleted, "The production batch is already completed.")
                : Result.Failure(
                    ErrorCode.StaleVersion,
                    "The batch changed while it was being completed. Refresh to see the latest state and try again.");
        }

        return Result.Success();
    }

    /// <inheritdoc />
    public async Task<BatchCompletionResult?> GetCompletionAsync(Guid batchId, CancellationToken cancellationToken)
    {
        ProductionBatch? batch = await _dbContext.ProductionBatches
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == batchId, cancellationToken)
            .ConfigureAwait(false);
        if (batch is null || batch.IdempotencyCompletionToken is null)
        {
            return null;
        }

        List<CompletedLineResult> lines = await _dbContext.ProductionBatchLines
            .AsNoTracking()
            .Where(line => line.ProductionBatchId == batchId && line.Disposition == LineDispositions.Completed)
            .OrderBy(line => line.CreatedAtUtc)
            .ThenBy(line => line.Id)
            .Select(line => new CompletedLineResult(
                line.Id,
                line.VariantId,
                line.PlannedQuantity,
                line.CompletedQuantity,
                line.ReworkQuantity,
                line.ScrapQuantity,
                line.CurrentStageId,
                line.ScrapReason))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new BatchCompletionResult(
            batch.Id,
            batch.Status ?? BatchCompletionPolicy.CompletedBatchStatus,
            ETag.Encode(batch.RowVersion),
            lines.Sum(line => line.AcceptedQuantity),
            lines.Sum(line => line.ReworkQuantity),
            lines.Sum(line => line.ScrapQuantity),
            lines);
    }

    private void ApplyLine(ProductionBatchLine line, CompletedLineRecord decided, BatchCompletionRecord record)
    {
        line.Disposition = LineDispositions.Completed;
        line.CompletedQuantity = decided.Accepted;
        line.ReworkQuantity = decided.Rework;
        line.ScrapQuantity = decided.Scrap;
        line.UpdatedAtUtc = record.CompletedAtUtc;

        if (decided.Scrap > 0)
        {
            line.ScrapReason = decided.ScrapReason;
            line.ScrapRecordedByUserId = record.ActorUserId;
            line.ScrapRecordedAtUtc = record.CompletedAtUtc;
        }

        if (decided.ReworkReturn is { } rework)
        {
            line.CurrentStageId = rework.StageId;
            line.WaitUntilUtc = rework.WaitUntilUtc;
            _dbContext.StageHistories.Add(new StageHistory
            {
                Id = rework.HistoryId,
                ProductionBatchLineId = line.Id,
                PriorStageId = decided.PriorStageId,
                WorkflowStageId = rework.StageId,
                EnteredAtUtc = record.CompletedAtUtc,
                ActorUserId = record.ActorUserId,
                EntryType = StageHistoryEntryTypes.Transition,
                Note = $"{decided.Rework} unit(s) returned for rework at batch completion.",
                Disposition = BatchCompletionPolicy.ReworkHistoryDisposition,
                CreatedAtUtc = record.CompletedAtUtc,
                UpdatedAtUtc = record.CompletedAtUtc,
            });
        }

        _dbContext.Entry(line).Property(candidate => candidate.RowVersion).OriginalValue = decided.RowVersion;
    }
}
