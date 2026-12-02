using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Sales;

/// <summary>What a reversal decision needs to know about one line of the sale being reversed.</summary>
/// <param name="SaleLineId">The sale line identifier.</param>
/// <param name="VariantId">The variant sold.</param>
/// <param name="PieceId">The piece sold, for a serialized variant.</param>
/// <param name="SoldQuantity">The whole-unit quantity sold on the line.</param>
/// <param name="ReturnedQuantity">The quantity already returned on earlier returns, whatever their disposition.</param>
public sealed record ReversalLineFacts(
    Guid SaleLineId,
    Guid VariantId,
    Guid? PieceId,
    int SoldQuantity,
    int ReturnedQuantity);

/// <summary>What a reversal decision needs to know about the sale being reversed.</summary>
/// <param name="SaleId">The sale identifier.</param>
/// <param name="IsReversal">Whether the sale is itself a reversal, which cannot be reversed.</param>
/// <param name="AlreadyReversed">Whether a reversal of the sale already exists.</param>
/// <param name="Channel">The sales channel, copied onto the reversal.</param>
/// <param name="EventId">The Event the sale took place at, copied onto the reversal.</param>
/// <param name="ContactId">The contact the sale is attributed to, copied onto the reversal.</param>
/// <param name="SourceLocationId">The Location the sale consumed stock from, or <see langword="null"/> when unknown.</param>
/// <param name="GrandTotal">The grand total collected on the sale.</param>
/// <param name="RefundedTotal">The sum of the refunds already recorded on returns of the sale.</param>
/// <param name="Lines">The sale lines, in a stable order.</param>
public sealed record ReversalSaleFacts(
    Guid SaleId,
    bool IsReversal,
    bool AlreadyReversed,
    string Channel,
    Guid? EventId,
    Guid? ContactId,
    Guid? SourceLocationId,
    decimal GrandTotal,
    decimal RefundedTotal,
    IReadOnlyList<ReversalLineFacts> Lines);

/// <summary>A decided reversal ready to be stored. The amount is already rounded to whole cents.</summary>
public sealed record NewSaleReversalRecord
{
    /// <summary>The original sale being reversed.</summary>
    public required Guid OriginalSaleId { get; init; }

    /// <summary>The sales channel, copied from the original.</summary>
    public required string Channel { get; init; }

    /// <summary>The Event of the original sale, if any.</summary>
    public Guid? EventId { get; init; }

    /// <summary>The contact of the original sale, if any.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The reversal date, anchored at the start of the local day.</summary>
    public required DateTimeOffset ReversalDate { get; init; }

    /// <summary>The money taken back, zero or negative, in whole cents.</summary>
    public required decimal Amount { get; init; }

    /// <summary>The compensating Return movement. <see langword="null"/> when nothing was left to compensate.</summary>
    public Guid? CompensatingMovementId { get; init; }
}

/// <summary>
/// Reads the facts a reversal depends on and writes the reversal. The store decides nothing about whether a reversal is
/// allowed. The use case decides, then calls the store inside a transaction it owns.
/// </summary>
public interface ISaleReversalStore
{
    /// <summary>
    /// Takes an update lock on the sale and on all of its lines, then reads the facts. The locks last until the caller's
    /// transaction ends, so two reversals of one sale queue, a return of one of its lines queues with a reversal, and the
    /// later command sees the earlier one's committed result.
    /// </summary>
    /// <param name="saleId">The sale identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The facts, or <see langword="null"/> when the sale does not exist.</returns>
    Task<ReversalSaleFacts?> LockAndReadFactsAsync(Guid saleId, CancellationToken cancellationToken);

    /// <summary>
    /// Ends the Sold disposition of a piece with one conditional update that matches only a piece that is still Sold, and
    /// sets it to Returned so a later sale can claim it again.
    /// </summary>
    /// <param name="pieceId">The piece identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or <see cref="ErrorCode.SerializedPieceUnavailable"/> when the piece was no longer Sold.</returns>
    Task<Result> EndSoldDispositionAsync(Guid pieceId, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts the reversal sale. It must run inside a transaction owned by the caller, which rolls back every write
    /// when a later step fails. The original sale, its lines, and the ledger rows are never modified.
    /// </summary>
    /// <param name="record">The decided reversal.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new reversal sale identifier.</returns>
    Task<Guid> SaveReversalAsync(NewSaleReversalRecord record, CancellationToken cancellationToken);
}
