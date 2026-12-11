using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Sales;

/// <summary>
/// The EF Core implementation of <see cref="ISaleStore"/>: parameterized reads of the Event facts a sale depends on,
/// and the write of the sale itself (requirements 9.3, 9.5, 9.6, 9.7, 9.13, 9.15).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of writes.</b> <see cref="RecordAsync"/> claims each serialized piece first, then records the Sale
/// movement through <see cref="IStockCommandService"/>, then inserts the Sale and its lines with the movement
/// identifier. The movement is recorded before the Sale row is added so the Sale is saved once, with its movement
/// reference set. The whole sequence runs in the caller's transaction. A failure at any step returns a failed result
/// and the caller's runner rolls back every earlier write, so a sale with one short line leaves no trace.
/// </para>
/// <para>
/// <b>One Sold disposition per piece.</b> A piece is claimed with one conditional update,
/// <c>WHERE SaleDisposition &lt;&gt; 'Sold' AND RowVersion = @rowVersion</c>. Two simultaneous sales of the same piece
/// cannot both match: the second waits on the row lock, then matches no row and is refused with
/// <see cref="ErrorCode.SerializedPieceUnavailable"/>. The pieces are read without tracking, so the stock command
/// service later loads each piece with the row version this update produced.
/// </para>
/// <para>
/// The cost columns of the Sale and every line are never assigned, so they stay <see langword="null"/> (requirement
/// 9.13). It captures the scoped context, so it is registered scoped.
/// </para>
/// </remarks>
public sealed class EfSaleStore : ISaleStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IStockCommandService _stockCommandService;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the store.</summary>
    /// <param name="dbContext">The scoped EF Core context shared with the caller's transaction.</param>
    /// <param name="stockCommandService">The seam that writes the Sale movement and balances.</param>
    /// <param name="identifierGenerator">Supplies identifiers for the new Sale and its lines.</param>
    /// <param name="timeProvider">Supplies the recorded instant.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public EfSaleStore(
        PenguinPlankDbContext dbContext,
        IStockCommandService stockCommandService,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(stockCommandService);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContext = dbContext;
        _stockCommandService = stockCommandService;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<SaleEventFacts?> GetEventAsync(Guid eventId, CancellationToken cancellationToken)
    {
        await HoldSharedEventLockAsync(eventId, cancellationToken).ConfigureAwait(false);
        var row = await _dbContext.Events
            .AsNoTracking()
            .Where(candidate => candidate.Id == eventId)
            .Select(candidate => new { candidate.Status })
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
        return new SaleEventFacts(EventStatusNames.FromStored(row.Status), eventLocationId);
    }

    // Holds a shared lock on the Event row until the sale transaction ends. Closing an Event takes an update lock and
    // then writes the row, so it waits for sales in flight, and a sale started after the close sees the Closed status
    // (requirement 12.10).
    private async Task HoldSharedEventLockAsync(Guid eventId, CancellationToken cancellationToken)
    {
        await _dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"SELECT [Id] FROM [Events] WITH (HOLDLOCK, ROWLOCK) WHERE [Id] = {eventId}",
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<EventStatus?> GetEventStatusAtLocationAsync(Guid locationId, CancellationToken cancellationToken)
    {
        Guid? eventId = await _dbContext.Locations
            .AsNoTracking()
            .Where(location => location.Id == locationId && location.Type == LocationType.Event)
            .Select(location => location.EventId)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (eventId is null)
        {
            return null;
        }

        await HoldSharedEventLockAsync(eventId.Value, cancellationToken).ConfigureAwait(false);
        var row = await _dbContext.Events
            .AsNoTracking()
            .Where(candidate => candidate.Id == eventId)
            .Select(candidate => new { candidate.Status })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : EventStatusNames.FromStored(row.Status);
    }

    /// <inheritdoc />
    public async Task<Result<Guid>> RecordAsync(NewSaleRecord record, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(actor);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Guid saleId = _identifierGenerator.NewId();

        Result claimed = await ClaimPiecesAsync(record.Lines, now, cancellationToken).ConfigureAwait(false);
        if (claimed.IsFailure)
        {
            return Result.Failure<Guid>(claimed.Error);
        }

        Result<Guid> movement = await _stockCommandService
            .RecordSaleMovementAsync(
                new SaleMovementRequest
                {
                    SaleId = saleId,
                    SourceLocationId = record.SourceLocationId,
                    Lines =
                    [
                        .. record.Lines.Select(line => new StockLineRequest
                        {
                            VariantId = line.VariantId,
                            PieceId = line.PieceId,
                            Quantity = line.Quantity,
                        }),
                    ],
                },
                actor,
                cancellationToken)
            .ConfigureAwait(false);
        if (movement.IsFailure)
        {
            return Result.Failure<Guid>(movement.Error);
        }

        _dbContext.Sales.Add(new Sale
        {
            Id = saleId,
            Channel = record.Channel,
            EventId = record.EventId,
            ExternalReference = record.ExternalReference,
            ContactId = record.ContactId,
            SaleDate = record.SaleDate,
            Subtotal = record.Totals.Subtotal,
            DiscountTotal = record.Totals.DiscountTotal,
            TaxTotal = record.Totals.TaxTotal,
            FeeTotal = 0m,
            GrandTotal = record.Totals.GrandTotal,
            CostSnapshot = null,
            PaymentMethod = record.PaymentMethod,
            MovementId = movement.Value,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        foreach (NewSaleLine line in record.Lines)
        {
            _dbContext.SaleLines.Add(new SaleLine
            {
                Id = _identifierGenerator.NewId(),
                SaleId = saleId,
                VariantId = line.VariantId,
                PieceId = line.PieceId,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                LineDiscount = line.LineDiscount,
                CostSnapshot = null,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
        }

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success(saleId);
    }

    private async Task<Result> ClaimPiecesAsync(
        IReadOnlyList<NewSaleLine> lines,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // Filtered to lines with a piece in the same expression.
        Guid[] pieceIds = [.. lines.Where(line => line.PieceId is not null).Select(line => line.PieceId!.Value).Distinct()];
        if (pieceIds.Length == 0)
        {
            return Result.Success();
        }

        var pieces = await _dbContext.ProductPieces
            .AsNoTracking()
            .Where(piece => pieceIds.Contains(piece.Id))
            .Select(piece => new PieceRow(piece.Id, piece.VariantId, piece.ActiveFlag, piece.SaleDisposition, piece.RowVersion))
            .ToDictionaryAsync(piece => piece.Id, cancellationToken)
            .ConfigureAwait(false);

        foreach (NewSaleLine line in lines)
        {
            if (line.PieceId is not Guid pieceId)
            {
                continue;
            }

            if (!pieces.TryGetValue(pieceId, out PieceRow? piece) || piece.VariantId != line.VariantId)
            {
                return Result.Failure(ErrorCode.NotFound, "The piece does not exist for the variant.");
            }

            Result usable = ArchivedMasterDataPolicy.CanTransact(piece.ActiveFlag);
            if (usable.IsFailure)
            {
                return usable;
            }

            Result sellable = SaleDispositionPolicy.ValidateCanSell(piece.SaleDisposition);
            if (sellable.IsFailure)
            {
                return sellable;
            }

            Result claimed = await ClaimPieceAsync(piece, now, cancellationToken).ConfigureAwait(false);
            if (claimed.IsFailure)
            {
                return claimed;
            }
        }

        return Result.Success();
    }

    // The conditional update is the guard (requirement 9.6): it matches only a piece that is not Sold and has not
    // changed since it was read, so the loser of a race matches no row.
    private async Task<Result> ClaimPieceAsync(PieceRow piece, DateTimeOffset now, CancellationToken cancellationToken)
    {
        string sold = SaleDisposition.Sold.ToString();
        int rows = await _dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE [ProductPieces]
                SET [SaleDisposition] = {sold}, [UpdatedAtUtc] = {now}
                WHERE [Id] = {piece.Id} AND [SaleDisposition] <> {sold} AND [RowVersion] = {piece.RowVersion}
                """,
                cancellationToken)
            .ConfigureAwait(false);
        if (rows == 1)
        {
            return Result.Success();
        }

        // No row matched: another sale took the piece, or the piece changed some other way since it was read.
        SaleDisposition current = await _dbContext.ProductPieces
            .AsNoTracking()
            .Where(candidate => candidate.Id == piece.Id)
            .Select(candidate => candidate.SaleDisposition)
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        return current == SaleDisposition.Sold
            ? SaleDispositionPolicy.ValidateCanSell(current)
            : Result.Failure(ErrorCode.StaleVersion, "A piece was changed by another command. Refresh and try again.");
    }

    private sealed record PieceRow(Guid Id, Guid VariantId, bool ActiveFlag, SaleDisposition SaleDisposition, byte[] RowVersion);
}
