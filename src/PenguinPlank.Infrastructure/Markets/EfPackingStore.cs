using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// The EF Core implementation of <see cref="IPackingStore"/>. It serializes pack commands of one variant, reads the
/// facts a decision needs, and writes the decided pack or checklist change. It makes no business decision.
/// </summary>
/// <remarks>
/// <para>
/// <b>Serialization.</b> <see cref="LockAndReadFactsAsync"/> takes <c>UPDLOCK, ROWLOCK</c> on the variant's balance row
/// at the Workshop Location, the same row an allocation locks and the stock transfer decreases, then reads. The caller
/// owns the transaction, so the lock is held until it commits or rolls back. A competing pack command of the same
/// variant blocks on the lock and reads the committed packed quantities after it, so two pack commands can never both
/// spend the same remaining plan or allocation.
/// </para>
/// <para>
/// <b>Writes.</b> <see cref="SavePackAsync"/> updates the item and the drawn allocations in one <c>SaveChanges</c>,
/// each guarded by its row version. It runs inside the transaction that also holds the stock transfer, so a failure
/// here rolls the transfer back. The store never writes a ledger movement or a balance; checking a line writes the line
/// only. It captures the scoped context, so it is registered scoped.
/// </para>
/// </remarks>
public sealed class EfPackingStore : IPackingStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IConcurrentUpdateExecutor _concurrentUpdateExecutor;

    /// <summary>Creates the store over the scoped context and the concurrency executor.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="concurrentUpdateExecutor">The optimistic-concurrency executor.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public EfPackingStore(PenguinPlankDbContext dbContext, IConcurrentUpdateExecutor concurrentUpdateExecutor)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(concurrentUpdateExecutor);

        _dbContext = dbContext;
        _concurrentUpdateExecutor = concurrentUpdateExecutor;
    }

    /// <inheritdoc />
    public async Task<PackFacts?> LockAndReadFactsAsync(Guid itemId, CancellationToken cancellationToken)
    {
        ItemRow? first = await ReadItemAsync(itemId, cancellationToken).ConfigureAwait(false);
        if (first is null)
        {
            return null;
        }

        Guid? workshopLocationId = await WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);

        if (first.ReferenceId is Guid lockVariantId && workshopLocationId is Guid lockLocationId)
        {
            await _dbContext.Database
                .ExecuteSqlInterpolatedAsync(
                    $"""
                    SELECT [Id] FROM [InventoryBalances] WITH (UPDLOCK, ROWLOCK)
                    WHERE [VariantId] = {lockVariantId} AND [LocationId] = {lockLocationId}
                    """,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // Read again now the lock is held, so the packed quantity is the committed one.
        ItemRow item = await ReadItemAsync(itemId, cancellationToken).ConfigureAwait(false) ?? first;
        bool isProduct = item.Kind == PackingItemKind.Product;
        Guid? variantId = isProduct ? item.ReferenceId : null;

        var storedEvent = await _dbContext.Events
            .AsNoTracking()
            .Where(candidate => candidate.Id == item.EventId)
            .Select(candidate => new { candidate.Status })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        Guid? eventLocationId = await _dbContext.Locations
            .AsNoTracking()
            .Where(location => location.Type == LocationType.Event && location.EventId == item.EventId)
            .Select(location => (Guid?)location.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        PackVariantFacts? variant = null;
        int workshopQuantity = 0;
        List<PackableAllocation> reserved = [];
        if (variantId is Guid id)
        {
            var storedVariant = await _dbContext.ProductVariants
                .AsNoTracking()
                .Where(candidate => candidate.Id == id)
                .Select(candidate => new { candidate.ActiveFlag, candidate.TrackingMode })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            variant = storedVariant is null ? null : new PackVariantFacts(storedVariant.ActiveFlag, storedVariant.TrackingMode);

            workshopQuantity = workshopLocationId is Guid balanceLocationId
                ? await _dbContext.InventoryBalances
                    .AsNoTracking()
                    .Where(balance => balance.VariantId == id && balance.LocationId == balanceLocationId)
                    .Select(balance => balance.Quantity)
                    .SingleOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false)
                : 0;

            reserved =
            [
                .. (await _dbContext.InventoryAllocations
                    .AsNoTracking()
                    .Where(allocation => allocation.EventId == item.EventId
                        && allocation.VariantId == id
                        && allocation.State == AllocationState.Reserved)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                    .Select(allocation => new PackableAllocation(
                        allocation.Id,
                        allocation.PieceId,
                        allocation.AllocatedQuantity,
                        allocation.FulfilledQuantity,
                        allocation.CreatedAtUtc)),
            ];
        }

        return new PackFacts
        {
            EventId = item.EventId,
            EventStatus = storedEvent is null ? null : EventStatusNames.FromStored(storedEvent.Status),
            Kind = item.Kind,
            VariantId = variantId,
            PlannedQuantity = item.PlannedQuantity,
            PackedQuantity = item.ActualQuantity,
            EventLocationId = eventLocationId,
            WorkshopLocationId = workshopLocationId,
            Variant = variant,
            WorkshopQuantity = workshopQuantity,
            ReservedAllocations = reserved,
        };
    }

    /// <inheritdoc />
    public async Task<Result> SavePackAsync(PackRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        EventPackingItem? item = await _dbContext.EventPackingItems
            .SingleOrDefaultAsync(candidate => candidate.Id == record.ItemId, cancellationToken)
            .ConfigureAwait(false);
        if (item is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The packing item does not exist.");
        }

        Guid[] allocationIds = [.. record.Draws.Select(draw => draw.AllocationId)];
        Dictionary<Guid, InventoryAllocation> allocations = await _dbContext.InventoryAllocations
            .Where(allocation => allocationIds.Contains(allocation.Id))
            .ToDictionaryAsync(allocation => allocation.Id, cancellationToken)
            .ConfigureAwait(false);

        foreach (AllocationDraw draw in record.Draws)
        {
            // An allocation released or drawn since it was read cannot be drawn again: that would deduct twice.
            if (!allocations.TryGetValue(draw.AllocationId, out InventoryAllocation? allocation)
                || allocation.State != AllocationState.Reserved
                || allocation.AllocatedQuantity - allocation.FulfilledQuantity < draw.Quantity)
            {
                return Result.Failure(
                    ErrorCode.StaleVersion,
                    "An allocation changed while the item was being packed. Refresh and try again.");
            }

            allocation.FulfilledQuantity += draw.Quantity;
            allocation.State = allocation.FulfilledQuantity == allocation.AllocatedQuantity
                ? AllocationState.Fulfilled
                : AllocationState.Reserved;
            allocation.UpdatedAtUtc = record.UpdatedAtUtc;
        }

        item.ActualQuantity += record.Quantity;
        item.AllocationId ??= record.Draws.Count > 0 ? record.Draws[0].AllocationId : null;
        item.UpdatedAtUtc = record.UpdatedAtUtc;

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(
                ErrorCode.StaleVersion,
                "The packing item or an allocation was changed by another command. Refresh and try again.");
        }

        return Result.Success();
    }

    /// <inheritdoc />
    public async Task<PackingItemSnapshot?> GetItemSnapshotAsync(Guid itemId, CancellationToken cancellationToken)
    {
        var row = await _dbContext.EventPackingItems
            .AsNoTracking()
            .Where(candidate => candidate.Id == itemId)
            .Select(candidate => new { candidate.ReferenceType, candidate.RowVersion })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return row is null ? null : new PackingItemSnapshot(ParseKind(row.ReferenceType), row.RowVersion);
    }

    /// <inheritdoc />
    public async Task<Result<byte[]>> SaveCheckAsync(
        PackingCheckRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        EventPackingItem? item = await _dbContext.EventPackingItems
            .SingleOrDefaultAsync(candidate => candidate.Id == record.ItemId, cancellationToken)
            .ConfigureAwait(false);
        if (item is null)
        {
            return Result.Failure<byte[]>(ErrorCode.NotFound, "The packing item does not exist.");
        }

        item.IsChecked = record.IsChecked;
        if (record.PackedQuantity is int packedQuantity)
        {
            item.ActualQuantity = packedQuantity;
        }

        item.UpdatedAtUtc = record.UpdatedAtUtc;

        Result saved = await _concurrentUpdateExecutor
            .ExecuteAsync(item, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
        return saved.IsFailure ? Result.Failure<byte[]>(saved.Error) : Result.Success(item.RowVersion);
    }

    private static PackingItemKind ParseKind(string referenceType) =>
        PackingItemKindNames.TryParse(referenceType, out PackingItemKind parsed) ? parsed : PackingItemKind.Product;

    private async Task<ItemRow?> ReadItemAsync(Guid itemId, CancellationToken cancellationToken)
    {
        var row = await _dbContext.EventPackingItems
            .AsNoTracking()
            .Where(candidate => candidate.Id == itemId)
            .Select(candidate => new
            {
                candidate.EventId,
                candidate.ReferenceType,
                candidate.ReferenceId,
                candidate.PlannedQuantity,
                candidate.ActualQuantity,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return row is null
            ? null
            : new ItemRow(row.EventId, ParseKind(row.ReferenceType), row.ReferenceId, row.PlannedQuantity, row.ActualQuantity);
    }

    private sealed record ItemRow(Guid EventId, PackingItemKind Kind, Guid? ReferenceId, int PlannedQuantity, int ActualQuantity);
}
