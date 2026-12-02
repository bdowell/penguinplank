using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace PenguinPlank.Infrastructure.Sales;

/// <summary>
/// The EF Core implementation of <see cref="ISaleReturnStore"/>: parameterized reads of the facts a return depends on,
/// the conditional update that ends a piece's Sold disposition, and the insert of the return (requirements 10.2, 10.6,
/// 10.13).
/// </summary>
/// <remarks>
/// <para>
/// <b>Serialization.</b> <see cref="LockAndReadFactsAsync"/> takes <c>UPDLOCK, ROWLOCK</c> on the sale line, then reads.
/// The caller owns the transaction, so the lock is held until it commits or rolls back. A competing return of the same
/// line waits on the lock and then reads the committed returned quantity, so the cumulative quantity never exceeds what
/// was sold. The lock does not modify the sale line, so its row version and values stay as recorded.
/// </para>
/// <para>
/// <b>Ending a Sold disposition.</b> <see cref="EndSoldDispositionAsync"/> is one conditional
/// <c>UPDATE ... WHERE SaleDisposition = 'Sold'</c>. Only one command can match the row. The piece is never tracked
/// before the update, so the stock command service that follows loads it with the row version the update produced. The
/// store captures the scoped context, so it is registered scoped.
/// </para>
/// </remarks>
public sealed class EfSaleReturnStore : ISaleReturnStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the store.</summary>
    /// <param name="dbContext">The scoped EF Core context shared with the caller's transaction.</param>
    /// <param name="identifierGenerator">Supplies identifiers for the new return and its line.</param>
    /// <param name="timeProvider">Supplies the recorded instant.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public EfSaleReturnStore(
        PenguinPlankDbContext dbContext,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContext = dbContext;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<ReturnLineFacts?> LockAndReadFactsAsync(Guid saleId, Guid saleLineId, CancellationToken cancellationToken)
    {
        await _dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"SELECT [Id] FROM [SaleLines] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {saleLineId} AND [SaleId] = {saleId}",
                cancellationToken)
            .ConfigureAwait(false);

        var line = await _dbContext.SaleLines
            .AsNoTracking()
            .Where(candidate => candidate.Id == saleLineId && candidate.SaleId == saleId)
            .Select(candidate => new { candidate.Id, candidate.VariantId, candidate.PieceId, candidate.Quantity })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (line is null)
        {
            return null;
        }

        int returned = await _dbContext.SaleReturnLines
            .AsNoTracking()
            .Where(candidate => candidate.OriginalSaleLineId == saleLineId)
            .SumAsync(candidate => (int?)candidate.Quantity, cancellationToken)
            .ConfigureAwait(false) ?? 0;

        SaleDisposition? pieceDisposition = null;
        if (line.PieceId is Guid pieceId)
        {
            pieceDisposition = await _dbContext.ProductPieces
                .AsNoTracking()
                .Where(candidate => candidate.Id == pieceId)
                .Select(candidate => (SaleDisposition?)candidate.SaleDisposition)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        bool saleIsReversed = await _dbContext.Sales
            .AsNoTracking()
            .AnyAsync(candidate => candidate.ReversalOfSaleId == saleId, cancellationToken)
            .ConfigureAwait(false);

        return new ReturnLineFacts(line.Id, line.VariantId, line.PieceId, line.Quantity, returned, pieceDisposition, saleIsReversed);
    }

    /// <inheritdoc />
    public async Task<ReturnLocationFacts?> GetLocationAsync(Guid locationId, CancellationToken cancellationToken)
    {
        LocationType? type = await _dbContext.Locations
            .AsNoTracking()
            .Where(location => location.Id == locationId)
            .Select(location => (LocationType?)location.Type)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return type is LocationType found ? new ReturnLocationFacts(found) : null;
    }

    /// <inheritdoc />
    public async Task<Guid?> GetQuarantineLocationIdAsync(CancellationToken cancellationToken)
    {
        Guid seededId = PhaseBReferenceData.QuarantineLocationId;
        return await _dbContext.Locations
            .AsNoTracking()
            .Where(location => location.Type == LocationType.Quarantine && location.ActiveFlag)
            .OrderBy(location => location.Id == seededId ? 0 : 1)
            .ThenBy(location => location.LocationCode)
            .Select(location => (Guid?)location.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<Result> EndSoldDispositionAsync(Guid pieceId, CancellationToken cancellationToken) =>
        SoldDispositionUpdater.EndAsync(_dbContext, pieceId, _timeProvider.GetUtcNow(), cancellationToken);

    /// <inheritdoc />
    public async Task<Guid> SaveReturnAsync(NewSaleReturnRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Guid returnId = _identifierGenerator.NewId();

        _dbContext.SaleReturns.Add(new SaleReturn
        {
            Id = returnId,
            SaleId = record.SaleId,
            ReturnDate = record.ReturnDate,
            RefundTotal = record.RefundAmount,
            CompensatingMovementId = record.CompensatingMovementId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        _dbContext.SaleReturnLines.Add(new SaleReturnLine
        {
            Id = _identifierGenerator.NewId(),
            SaleReturnId = returnId,
            OriginalSaleLineId = record.SaleLineId,
            Quantity = record.Quantity,
            RefundAmount = record.RefundAmount,
            RestockDisposition = ReturnDispositionNames.ToStored(record.Disposition),
            Reason = record.Reason,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return returnId;
    }
}
