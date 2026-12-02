using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Sales;

namespace PenguinPlank.Application.Sales;

/// <summary>What a return decision needs to know about the sale line being returned.</summary>
/// <param name="SaleLineId">The sale line identifier.</param>
/// <param name="VariantId">The variant sold.</param>
/// <param name="PieceId">The piece sold, for a serialized variant.</param>
/// <param name="SoldQuantity">The whole-unit quantity sold on the line.</param>
/// <param name="ReturnedQuantity">The quantity already returned on earlier returns, whatever their disposition.</param>
/// <param name="PieceDisposition">The current sale disposition of the piece, or <see langword="null"/> without a piece.</param>
/// <param name="SaleIsReversed">Whether the sale has been reversed, after which no further return is accepted.</param>
public sealed record ReturnLineFacts(
    Guid SaleLineId,
    Guid VariantId,
    Guid? PieceId,
    int SoldQuantity,
    int ReturnedQuantity,
    SaleDisposition? PieceDisposition,
    bool SaleIsReversed = false);

/// <summary>What a return decision needs to know about a Location.</summary>
/// <param name="Type">The Location type.</param>
public sealed record ReturnLocationFacts(LocationType Type);

/// <summary>A decided return ready to be stored. The refund is already rounded to whole cents.</summary>
public sealed record NewSaleReturnRecord
{
    /// <summary>The sale being returned against.</summary>
    public required Guid SaleId { get; init; }

    /// <summary>The original sale line.</summary>
    public required Guid SaleLineId { get; init; }

    /// <summary>The return date, anchored at the start of the local day.</summary>
    public required DateTimeOffset ReturnDate { get; init; }

    /// <summary>The whole-unit quantity returned.</summary>
    public required int Quantity { get; init; }

    /// <summary>The refund in whole cents.</summary>
    public required decimal RefundAmount { get; init; }

    /// <summary>The disposition.</summary>
    public required ReturnDisposition Disposition { get; init; }

    /// <summary>The trimmed reason, or <see langword="null"/> when none was given.</summary>
    public string? Reason { get; init; }

    /// <summary>The Return movement that restored the stock. <see langword="null"/> for a Scrap, which moves no stock.</summary>
    public Guid? CompensatingMovementId { get; init; }
}

/// <summary>
/// Reads the facts a return depends on and writes the return. The store decides nothing about whether a return is
/// allowed. The use case decides, then calls the store inside a transaction it owns.
/// </summary>
public interface ISaleReturnStore
{
    /// <summary>
    /// Takes an update lock on the sale line and reads its facts. The lock lasts until the caller's transaction ends, so
    /// two returns of one line queue, and the later one sees the earlier one's committed quantity.
    /// </summary>
    /// <param name="saleId">The sale identifier.</param>
    /// <param name="saleLineId">The sale line identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The facts, or <see langword="null"/> when the sale has no such line.</returns>
    Task<ReturnLineFacts?> LockAndReadFactsAsync(Guid saleId, Guid saleLineId, CancellationToken cancellationToken);

    /// <summary>Gets the facts of a Location.</summary>
    /// <param name="locationId">The Location identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The facts, or <see langword="null"/> when the Location does not exist.</returns>
    Task<ReturnLocationFacts?> GetLocationAsync(Guid locationId, CancellationToken cancellationToken);

    /// <summary>Gets the active Quarantine Location, preferring the seeded default.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The Location identifier, or <see langword="null"/> when no active Quarantine Location exists.</returns>
    Task<Guid?> GetQuarantineLocationIdAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Ends the Sold disposition of a piece with one conditional update that matches only a piece that is still Sold, and
    /// sets it to Returned so a later sale can claim it again.
    /// </summary>
    /// <param name="pieceId">The piece identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or <see cref="ErrorCode.SerializedPieceUnavailable"/> when the piece was no longer Sold.</returns>
    Task<Result> EndSoldDispositionAsync(Guid pieceId, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts the return and its line. It must run inside a transaction owned by the caller, which rolls back every
    /// write when a later step fails.
    /// </summary>
    /// <param name="record">The decided return.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new return identifier.</returns>
    Task<Guid> SaveReturnAsync(NewSaleReturnRecord record, CancellationToken cancellationToken);
}
