using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Sales;

/// <summary>
/// The EF Core implementation of <see cref="ISaleReversalStore"/>: parameterized reads of the facts a reversal depends
/// on, the conditional update that ends a piece's Sold disposition, and the insert of the linked reversal sale
/// (requirements 10.8, 10.10, 10.11, 10.13).
/// </summary>
/// <remarks>
/// <para>
/// <b>Serialization.</b> <see cref="LockAndReadFactsAsync"/> takes <c>UPDLOCK, ROWLOCK</c> on the sale row, then on all
/// of its lines, and only then reads. The caller owns the transaction, so the locks are held until it commits or rolls
/// back. A competing reversal of the same sale waits on the sale lock and then sees the committed reversal. A return of
/// one of the lines waits on its line lock, so the reversal reads the committed returned quantity. The locks do not
/// modify the rows, so the original sale and its lines keep their values and row versions.
/// </para>
/// <para>
/// <b>Backstop.</b> The filtered unique index <c>UX_Sales_ReversalOfSaleId</c> still allows only one reversal per sale,
/// so a path that bypassed the lock could not store a second one.
/// </para>
/// <para>
/// The reversal sale gets no lines, so every sale line row stays the record of what was sold. It captures the scoped
/// context, so it is registered scoped.
/// </para>
/// </remarks>
public sealed class EfSaleReversalStore : ISaleReversalStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the store.</summary>
    /// <param name="dbContext">The scoped EF Core context shared with the caller's transaction.</param>
    /// <param name="identifierGenerator">Supplies the identifier of the reversal sale.</param>
    /// <param name="timeProvider">Supplies the recorded instant.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public EfSaleReversalStore(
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
    public async Task<ReversalSaleFacts?> LockAndReadFactsAsync(Guid saleId, CancellationToken cancellationToken)
    {
        await _dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"SELECT [Id] FROM [Sales] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {saleId}",
                cancellationToken)
            .ConfigureAwait(false);
        await _dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"SELECT [Id] FROM [SaleLines] WITH (UPDLOCK, ROWLOCK) WHERE [SaleId] = {saleId}",
                cancellationToken)
            .ConfigureAwait(false);

        var sale = await _dbContext.Sales
            .AsNoTracking()
            .Where(candidate => candidate.Id == saleId)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.Channel,
                candidate.EventId,
                candidate.ContactId,
                candidate.GrandTotal,
                candidate.MovementId,
                candidate.ReversalOfSaleId,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (sale is null)
        {
            return null;
        }

        bool alreadyReversed = await _dbContext.Sales
            .AsNoTracking()
            .AnyAsync(candidate => candidate.ReversalOfSaleId == saleId, cancellationToken)
            .ConfigureAwait(false);

        Guid? sourceLocationId = sale.MovementId is null
            ? null
            : await _dbContext.InventoryMovements
                .AsNoTracking()
                .Where(movement => movement.Id == sale.MovementId)
                .Select(movement => movement.SourceLocationId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

        decimal refunded = await _dbContext.SaleReturns
            .AsNoTracking()
            .Where(candidate => candidate.SaleId == saleId)
            .SumAsync(candidate => (decimal?)candidate.RefundTotal, cancellationToken)
            .ConfigureAwait(false) ?? 0m;

        var lines = await _dbContext.SaleLines
            .AsNoTracking()
            .Where(line => line.SaleId == saleId)
            .OrderBy(line => line.CreatedAtUtc)
            .ThenBy(line => line.Id)
            .Select(line => new { line.Id, line.VariantId, line.PieceId, line.Quantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, int> returnedByLine = await _dbContext.SaleReturnLines
            .AsNoTracking()
            .Where(returnLine => _dbContext.SaleLines.Any(line => line.Id == returnLine.OriginalSaleLineId && line.SaleId == saleId))
            .GroupBy(returnLine => returnLine.OriginalSaleLineId)
            .Select(group => new { LineId = group.Key, Quantity = group.Sum(returnLine => returnLine.Quantity) })
            .ToDictionaryAsync(row => row.LineId, row => row.Quantity, cancellationToken)
            .ConfigureAwait(false);

        return new ReversalSaleFacts(
            sale.Id,
            sale.ReversalOfSaleId is not null,
            alreadyReversed,
            sale.Channel,
            sale.EventId,
            sale.ContactId,
            sourceLocationId,
            sale.GrandTotal,
            refunded,
            [
                .. lines.Select(line => new ReversalLineFacts(
                    line.Id,
                    line.VariantId,
                    line.PieceId,
                    line.Quantity,
                    returnedByLine.GetValueOrDefault(line.Id))),
            ]);
    }

    /// <inheritdoc />
    public Task<Result> EndSoldDispositionAsync(Guid pieceId, CancellationToken cancellationToken) =>
        SoldDispositionUpdater.EndAsync(_dbContext, pieceId, _timeProvider.GetUtcNow(), cancellationToken);

    /// <inheritdoc />
    public async Task<Guid> SaveReversalAsync(NewSaleReversalRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Guid reversalId = _identifierGenerator.NewId();

        _dbContext.Sales.Add(new Sale
        {
            Id = reversalId,
            Channel = record.Channel,
            EventId = record.EventId,
            ContactId = record.ContactId,
            SaleDate = record.ReversalDate,
            Subtotal = record.Amount,
            DiscountTotal = 0m,
            TaxTotal = 0m,
            FeeTotal = 0m,
            GrandTotal = record.Amount,
            CostSnapshot = null,
            PaymentMethod = null,
            ReversalOfSaleId = record.OriginalSaleId,
            MovementId = record.CompensatingMovementId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return reversalId;
    }
}
