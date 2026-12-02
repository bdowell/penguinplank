using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// The EF Core implementation of <see cref="IEventStockStore"/>: parameterized reads of an Event's Locations and the
/// stock held at its Event Location, and the release of its Reserved allocations. It makes no business decision and
/// never writes a ledger movement or a balance.
/// </summary>
/// <remarks>
/// Releasing allocations updates each row under its row version, so a pack command that drew an allocation
/// concurrently makes the release fail with <see cref="ErrorCode.StaleVersion"/> instead of releasing quantity that
/// was already packed. It captures the scoped context, so it is registered scoped.
/// </remarks>
public sealed class EfEventStockStore : IEventStockStore
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the store over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfEventStockStore(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<EventStockContext?> GetContextAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var row = await _dbContext.Events
            .AsNoTracking()
            .Where(candidate => candidate.Id == eventId)
            .Select(candidate => new { candidate.Status, candidate.RowVersion })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        Guid? eventLocationId = await _dbContext.Locations
            .AsNoTracking()
            .Where(location => location.Type == LocationType.Event && location.EventId == eventId)
            .Select(location => (Guid?)location.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        Guid? workshopLocationId = await WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);

        return new EventStockContext(EventStatusNames.FromStored(row.Status), row.RowVersion, eventLocationId, workshopLocationId);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EventStockLine>> ListStockAsync(Guid eventLocationId, CancellationToken cancellationToken)
    {
        var balances = await _dbContext.InventoryBalances
            .AsNoTracking()
            .Where(balance => balance.LocationId == eventLocationId && balance.Quantity > 0)
            .Select(balance => new { balance.VariantId, balance.Quantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (balances.Count == 0)
        {
            return [];
        }

        Guid[] variantIds = [.. balances.Select(balance => balance.VariantId)];
        var variants = await _dbContext.ProductVariants
            .AsNoTracking()
            .Where(variant => variantIds.Contains(variant.Id))
            .Select(variant => new { variant.Id, variant.Name, variant.Sku, variant.TrackingMode })
            .ToDictionaryAsync(variant => variant.Id, cancellationToken)
            .ConfigureAwait(false);

        var pieces = await _dbContext.ProductPieces
            .AsNoTracking()
            .Where(piece => piece.CurrentLocationId == eventLocationId && variantIds.Contains(piece.VariantId))
            .Select(piece => new { piece.Id, piece.VariantId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return
        [
            .. balances
                .Select(balance =>
                {
                    var variant = variants.GetValueOrDefault(balance.VariantId);
                    TrackingMode mode = variant?.TrackingMode ?? TrackingMode.Quantity;
                    return new EventStockLine
                    {
                        VariantId = balance.VariantId,
                        Label = variant is null ? null : variant.Name ?? variant.Sku,
                        TrackingMode = mode,
                        Quantity = balance.Quantity,
                        PieceIds = mode == TrackingMode.Serialized
                            ? [.. pieces.Where(piece => piece.VariantId == balance.VariantId).Select(piece => piece.Id).Order()]
                            : [],
                    };
                })
                .OrderBy(line => line.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(line => line.VariantId),
        ];
    }

    /// <inheritdoc />
    public async Task<Result<int>> ReleaseUnfulfilledAllocationsAsync(
        Guid eventId,
        DateTimeOffset releasedAtUtc,
        CancellationToken cancellationToken)
    {
        List<InventoryAllocation> reserved = await _dbContext.InventoryAllocations
            .Where(allocation => allocation.EventId == eventId && allocation.State == AllocationState.Reserved)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (reserved.Count == 0)
        {
            return Result.Success(0);
        }

        foreach (InventoryAllocation allocation in reserved)
        {
            allocation.State = AllocationState.Released;
            allocation.UpdatedAtUtc = releasedAtUtc;
        }

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure<int>(
                ErrorCode.StaleVersion,
                "An allocation changed while the event was being canceled. Refresh and try again.");
        }

        return Result.Success(reserved.Count);
    }
}
