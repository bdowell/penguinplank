using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// The EF Core implementation of <see cref="IAllocationStore"/>. It serializes allocations of one variant, reads the
/// facts a decision needs, and writes the decided allocation or release. It makes no business decision.
/// </summary>
/// <remarks>
/// <para>
/// <b>Serialization.</b> <see cref="LockAndReadFactsAsync"/> takes <c>UPDLOCK, ROWLOCK</c> on the variant's balance row
/// at the Workshop Location, then reads. The caller owns the transaction, so the lock is held until it commits or rolls
/// back. A competing allocation of the same variant blocks on the lock and reads the committed allocations after it, so
/// the sum of accepted allocations never exceeds the Workshop quantity. When the variant has no Workshop balance row
/// there is no stock, every request is refused, and nothing needs serializing. The lock also makes a concurrent stock
/// decrease of that balance wait.
/// </para>
/// <para>
/// <b>Active allocations.</b> Only Reserved allocations are active. Their unfulfilled quantity (allocated less
/// fulfilled) is still held at the Workshop, because packing has already moved the fulfilled part out of it.
/// </para>
/// <para>
/// The store only reads <c>InventoryBalances</c>. It never writes a balance or a ledger movement. It captures the
/// scoped context, so it is registered scoped.
/// </para>
/// </remarks>
public sealed class EfAllocationStore : IAllocationStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IConcurrentUpdateExecutor _concurrentUpdateExecutor;

    /// <summary>Creates the store over the scoped context and the concurrency executor.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="concurrentUpdateExecutor">The optimistic-concurrency executor.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public EfAllocationStore(PenguinPlankDbContext dbContext, IConcurrentUpdateExecutor concurrentUpdateExecutor)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(concurrentUpdateExecutor);

        _dbContext = dbContext;
        _concurrentUpdateExecutor = concurrentUpdateExecutor;
    }

    /// <inheritdoc />
    public async Task<AllocationFacts> LockAndReadFactsAsync(
        Guid eventId,
        Guid variantId,
        Guid? pieceId,
        CancellationToken cancellationToken)
    {
        Guid? workshopLocationId = await WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);

        if (workshopLocationId is Guid lockLocationId)
        {
            await _dbContext.Database
                .ExecuteSqlInterpolatedAsync(
                    $"""
                    SELECT [Id] FROM [InventoryBalances] WITH (UPDLOCK, ROWLOCK)
                    WHERE [VariantId] = {variantId} AND [LocationId] = {lockLocationId}
                    """,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // The row is wrapped so an Event with a null stored status is told apart from a missing Event.
        var storedEvent = await _dbContext.Events
            .AsNoTracking()
            .Where(candidate => candidate.Id == eventId)
            .Select(candidate => new { candidate.Status })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var storedVariant = await _dbContext.ProductVariants
            .AsNoTracking()
            .Where(candidate => candidate.Id == variantId)
            .Select(candidate => new { candidate.ActiveFlag, candidate.TrackingMode })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        int workshopQuantity = workshopLocationId is Guid balanceLocationId
            ? await _dbContext.InventoryBalances
                .AsNoTracking()
                .Where(balance => balance.VariantId == variantId && balance.LocationId == balanceLocationId)
                .Select(balance => balance.Quantity)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false)
            : 0;

        int activeAllocated = await _dbContext.InventoryAllocations
            .AsNoTracking()
            .Where(allocation => allocation.VariantId == variantId && allocation.State == AllocationState.Reserved)
            .SumAsync(allocation => (int?)(allocation.AllocatedQuantity - allocation.FulfilledQuantity), cancellationToken)
            .ConfigureAwait(false) ?? 0;

        return new AllocationFacts
        {
            EventStatus = storedEvent is null ? null : EventStatusNames.FromStored(storedEvent.Status),
            Variant = storedVariant is null ? null : new AllocationVariantFacts(storedVariant.ActiveFlag, storedVariant.TrackingMode),
            Piece = pieceId is Guid id ? await ReadPieceAsync(id, cancellationToken).ConfigureAwait(false) : null,
            WorkshopQuantity = workshopQuantity,
            ActiveAllocatedQuantity = activeAllocated,
        };
    }

    /// <inheritdoc />
    public async Task AddAsync(NewAllocationRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        _dbContext.InventoryAllocations.Add(new InventoryAllocation
        {
            Id = record.AllocationId,
            EventId = record.EventId,
            VariantId = record.VariantId,
            PieceId = record.PieceId,
            AllocatedQuantity = record.Quantity,
            State = AllocationState.Reserved,
            FulfilledQuantity = 0,
            CreatedAtUtc = record.CreatedAtUtc,
            UpdatedAtUtc = record.CreatedAtUtc,
        });

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AllocationSnapshot?> GetSnapshotAsync(Guid allocationId, CancellationToken cancellationToken)
    {
        var row = await _dbContext.InventoryAllocations
            .AsNoTracking()
            .Where(candidate => candidate.Id == allocationId)
            .Select(candidate => new { candidate.State, candidate.RowVersion })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return row is null ? null : new AllocationSnapshot(row.State, row.RowVersion);
    }

    /// <inheritdoc />
    public async Task<Result<byte[]>> SaveReleaseAsync(
        AllocationReleaseRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        InventoryAllocation? allocation = await _dbContext.InventoryAllocations
            .SingleOrDefaultAsync(candidate => candidate.Id == record.AllocationId, cancellationToken)
            .ConfigureAwait(false);
        if (allocation is null)
        {
            return Result.Failure<byte[]>(ErrorCode.NotFound, "The allocation does not exist.");
        }

        allocation.State = AllocationState.Released;
        allocation.UpdatedAtUtc = record.UpdatedAtUtc;

        Result saved = await _concurrentUpdateExecutor
            .ExecuteAsync(allocation, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
        return saved.IsFailure ? Result.Failure<byte[]>(saved.Error) : Result.Success(allocation.RowVersion);
    }

    private async Task<AllocationPieceFacts?> ReadPieceAsync(Guid pieceId, CancellationToken cancellationToken)
    {
        var piece = await _dbContext.ProductPieces
            .AsNoTracking()
            .Where(candidate => candidate.Id == pieceId)
            .Select(candidate => new { candidate.VariantId, candidate.ActiveFlag, candidate.SaleDisposition })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (piece is null)
        {
            return null;
        }

        bool hasActiveAllocation = await _dbContext.InventoryAllocations
            .AsNoTracking()
            .AnyAsync(
                allocation => allocation.PieceId == pieceId && allocation.State == AllocationState.Reserved,
                cancellationToken)
            .ConfigureAwait(false);

        return new AllocationPieceFacts(
            piece.VariantId,
            piece.ActiveFlag,
            piece.SaleDisposition == SaleDisposition.Sold,
            hasActiveAllocation);
    }
}
