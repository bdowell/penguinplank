using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Sales;

/// <summary>
/// The EF Core implementation of <see cref="ISaleReversalReader"/>: a parameterized, no-tracking query that
/// materializes into an Application read model, so no <c>IQueryable</c> or EF entity leaves the boundary. It reads no
/// cost column, so no actor is needed. It captures the scoped context, so it is registered scoped.
/// </summary>
public sealed class EfSaleReversalReader : ISaleReversalReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfSaleReversalReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<SaleReversalView?> GetAsync(Guid reversalId, CancellationToken cancellationToken)
    {
        var header = await _dbContext.Sales
            .AsNoTracking()
            .Where(candidate => candidate.Id == reversalId && candidate.ReversalOfSaleId != null)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.ReversalOfSaleId,
                candidate.SaleDate,
                candidate.GrandTotal,
                candidate.MovementId,
                candidate.CreatedAtUtc,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (header is null || header.ReversalOfSaleId is not Guid originalSaleId)
        {
            return null;
        }

        Guid? locationId = null;
        string? reason = null;
        List<SaleReversalLineView> lines = [];
        if (header.MovementId is Guid movementId)
        {
            var movement = await _dbContext.InventoryMovements
                .AsNoTracking()
                .Where(candidate => candidate.Id == movementId)
                .Select(candidate => new { candidate.DestinationLocationId, candidate.Reason })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            locationId = movement?.DestinationLocationId;
            reason = movement?.Reason;

            lines = await _dbContext.InventoryMovementLines
                .AsNoTracking()
                .Where(line => line.InventoryMovementId == movementId)
                .OrderBy(line => line.CreatedAtUtc)
                .ThenBy(line => line.Id)
                .Select(line => new SaleReversalLineView
                {
                    VariantId = line.VariantId,
                    PieceId = line.PieceId,
                    Quantity = line.Quantity,
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return new SaleReversalView
        {
            ReversalId = header.Id,
            OriginalSaleId = originalSaleId,
            ReversalDate = header.SaleDate,
            Amount = header.GrandTotal,
            LocationId = locationId,
            Reason = reason,
            MovementId = header.MovementId,
            CreatedAtUtc = header.CreatedAtUtc,
            Lines = lines,
        };
    }
}
