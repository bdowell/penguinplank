using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Inventory;

/// <summary>
/// The EF Core implementation of <see cref="ILookupStore"/>: parameterized, no-tracking, read-only queries
/// (requirements 11.1, 11.3, 11.6, 11.7).
/// </summary>
/// <remarks>
/// Codes are compared with SQL equality so the unique SKU, barcode, and piece-code indexes are used. The
/// comparison is case-insensitive because the database uses a case-insensitive collation; the integration tests
/// verify that. The store never calls <c>SaveChanges</c>.
/// </remarks>
public sealed class EfLookupStore : ILookupStore
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the store.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfLookupStore(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<LookupResult?> FindAsync(string normalizedCode, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedCode);

        ProductVariant? bySku = await _dbContext.ProductVariants
            .AsNoTracking()
            .FirstOrDefaultAsync(variant => variant.Sku == normalizedCode, cancellationToken)
            .ConfigureAwait(false);
        if (bySku is not null)
        {
            return await ToVariantResultAsync(bySku, LookupMatchKind.Sku, cancellationToken).ConfigureAwait(false);
        }

        ProductVariant? byBarcode = await _dbContext.ProductVariants
            .AsNoTracking()
            .FirstOrDefaultAsync(variant => variant.Barcode == normalizedCode, cancellationToken)
            .ConfigureAwait(false);
        if (byBarcode is not null)
        {
            return await ToVariantResultAsync(byBarcode, LookupMatchKind.Barcode, cancellationToken).ConfigureAwait(false);
        }

        ProductPiece? piece = await _dbContext.ProductPieces
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.PieceCode == normalizedCode, cancellationToken)
            .ConfigureAwait(false);
        return piece is null
            ? null
            : await ToPieceResultAsync(piece, cancellationToken).ConfigureAwait(false);
    }

    private async Task<LookupResult> ToVariantResultAsync(
        ProductVariant variant,
        LookupMatchKind matchKind,
        CancellationToken cancellationToken)
    {
        LookupLocationQuantity[] onHand = await (
            from balance in _dbContext.InventoryBalances.AsNoTracking()
            join location in _dbContext.Locations.AsNoTracking() on balance.LocationId equals location.Id
            where balance.VariantId == variant.Id
            orderby location.Name, location.Id
            select new LookupLocationQuantity(location.Id, location.Name, balance.Quantity))
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        return new LookupResult
        {
            MatchKind = matchKind,
            VariantId = variant.Id,
            Sku = variant.Sku,
            Barcode = variant.Barcode,
            VariantName = variant.Name,
            IsArchived = !variant.ActiveFlag,
            OnHand = onHand,
        };
    }

    private async Task<LookupResult> ToPieceResultAsync(ProductPiece piece, CancellationToken cancellationToken)
    {
        ProductVariant variant = await _dbContext.ProductVariants
            .AsNoTracking()
            .FirstAsync(candidate => candidate.Id == piece.VariantId, cancellationToken)
            .ConfigureAwait(false);

        // A piece is one physical item: it is on hand once at its current Location unless it has been sold.
        LookupLocationQuantity[] onHand = [];
        if (piece.CurrentLocationId is Guid locationId && piece.SaleDisposition != SaleDisposition.Sold)
        {
            onHand = await _dbContext.Locations
                .AsNoTracking()
                .Where(location => location.Id == locationId)
                .Select(location => new LookupLocationQuantity(location.Id, location.Name, 1))
                .ToArrayAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return new LookupResult
        {
            MatchKind = LookupMatchKind.PieceCode,
            VariantId = variant.Id,
            Sku = variant.Sku,
            Barcode = variant.Barcode,
            VariantName = variant.Name,
            PieceId = piece.Id,
            PieceCode = piece.PieceCode,
            IsArchived = !piece.ActiveFlag || !variant.ActiveFlag,
            OnHand = onHand,
        };
    }
}
