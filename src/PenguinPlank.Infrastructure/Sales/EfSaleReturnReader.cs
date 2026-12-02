using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Sales;

/// <summary>
/// The EF Core implementation of <see cref="ISaleReturnReader"/>: a parameterized, no-tracking query that materializes
/// into an Application read model, so no <c>IQueryable</c> or EF entity leaves the boundary. It reads no cost column,
/// so no actor is needed. It captures the scoped context, so it is registered scoped.
/// </summary>
public sealed class EfSaleReturnReader : ISaleReturnReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfSaleReturnReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<SaleReturnView?> GetAsync(Guid returnId, CancellationToken cancellationToken)
    {
        var header = await _dbContext.SaleReturns
            .AsNoTracking()
            .Where(candidate => candidate.Id == returnId)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.SaleId,
                candidate.ReturnDate,
                candidate.CompensatingMovementId,
                candidate.CreatedAtUtc,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (header is null)
        {
            return null;
        }

        var line = await _dbContext.SaleReturnLines
            .AsNoTracking()
            .Where(candidate => candidate.SaleReturnId == returnId)
            .OrderBy(candidate => candidate.CreatedAtUtc)
            .ThenBy(candidate => candidate.Id)
            .Select(candidate => new
            {
                candidate.OriginalSaleLineId,
                candidate.Quantity,
                candidate.RefundAmount,
                candidate.RestockDisposition,
                candidate.Reason,
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (line is null)
        {
            return null;
        }

        Guid? locationId = header.CompensatingMovementId is null
            ? null
            : await _dbContext.InventoryMovements
                .AsNoTracking()
                .Where(movement => movement.Id == header.CompensatingMovementId)
                .Select(movement => movement.DestinationLocationId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

        return new SaleReturnView
        {
            ReturnId = header.Id,
            SaleId = header.SaleId,
            SaleLineId = line.OriginalSaleLineId,
            ReturnDate = header.ReturnDate,
            Quantity = line.Quantity,
            RefundAmount = line.RefundAmount,
            Disposition = line.RestockDisposition,
            LocationId = locationId,
            Reason = line.Reason,
            MovementId = header.CompensatingMovementId,
            CreatedAtUtc = header.CreatedAtUtc,
        };
    }
}
