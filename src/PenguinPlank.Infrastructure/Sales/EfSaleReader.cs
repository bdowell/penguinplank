using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Sales;

/// <summary>
/// The EF Core implementation of <see cref="ISaleReader"/>: parameterized, no-tracking queries that materialize into
/// Application read models, so no <c>IQueryable</c> or EF entity leaves the boundary.
/// </summary>
/// <remarks>
/// The cost snapshot columns are projected only for an Owner. For Staff the query yields <see langword="null"/> in
/// their place, so a stored cost never reaches a Staff projection (requirement 9.14). Lines are ordered by creation
/// instant then identifier, which is stable but is not the submitted order. It captures the scoped context, so it is
/// registered scoped.
/// </remarks>
public sealed class EfSaleReader : ISaleReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfSaleReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<SaleView?> GetAsync(Guid saleId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        bool includeCost = StaffFieldExclusionPolicy.CanViewOwnerFields(actor.Role);

        var sale = await _dbContext.Sales
            .AsNoTracking()
            .Where(candidate => candidate.Id == saleId)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.Channel,
                candidate.EventId,
                candidate.ExternalReference,
                candidate.ContactId,
                candidate.SaleDate,
                candidate.Subtotal,
                candidate.DiscountTotal,
                candidate.TaxTotal,
                candidate.FeeTotal,
                candidate.GrandTotal,
                candidate.PaymentMethod,
                candidate.MovementId,
                CostSnapshot = includeCost ? candidate.CostSnapshot : null,
                candidate.CreatedAtUtc,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (sale is null)
        {
            return null;
        }

        List<SaleLineView> lines = await _dbContext.SaleLines
            .AsNoTracking()
            .Where(line => line.SaleId == saleId)
            .OrderBy(line => line.CreatedAtUtc)
            .ThenBy(line => line.Id)
            .Select(line => new SaleLineView
            {
                SaleLineId = line.Id,
                VariantId = line.VariantId,
                PieceId = line.PieceId,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                LineDiscount = line.LineDiscount,
                CostSnapshot = includeCost ? line.CostSnapshot : null,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Guid? locationId = sale.MovementId is null
            ? null
            : await _dbContext.InventoryMovements
                .AsNoTracking()
                .Where(movement => movement.Id == sale.MovementId)
                .Select(movement => movement.SourceLocationId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

        return new SaleView
        {
            SaleId = sale.Id,
            Channel = sale.Channel,
            EventId = sale.EventId,
            LocationId = locationId,
            ExternalReference = sale.ExternalReference,
            ContactId = sale.ContactId,
            SaleDate = sale.SaleDate,
            Subtotal = sale.Subtotal,
            DiscountTotal = sale.DiscountTotal,
            TaxTotal = sale.TaxTotal,
            FeeTotal = sale.FeeTotal,
            GrandTotal = sale.GrandTotal,
            PaymentMethod = sale.PaymentMethod is { } method ? PaymentMethodNames.ToStored(method) : null,
            MovementId = sale.MovementId,
            CostSnapshot = sale.CostSnapshot,
            CreatedAtUtc = sale.CreatedAtUtc,
            Lines = lines,
        };
    }
}
