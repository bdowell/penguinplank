using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;

namespace PenguinPlank.Application.Sales;

/// <summary>One validated, rounded sale line ready to be stored.</summary>
/// <param name="VariantId">The variant sold.</param>
/// <param name="PieceId">The piece sold, for a serialized variant.</param>
/// <param name="Quantity">The whole-unit quantity sold.</param>
/// <param name="UnitPrice">The unit price in whole cents.</param>
/// <param name="LineDiscount">The line discount in whole cents.</param>
public sealed record NewSaleLine(Guid VariantId, Guid? PieceId, int Quantity, decimal UnitPrice, decimal LineDiscount);

/// <summary>A validated sale ready to be stored. Every amount is already rounded to whole cents.</summary>
public sealed record NewSaleRecord
{
    /// <summary>The sale date, anchored at the start of the local day.</summary>
    public required DateTimeOffset SaleDate { get; init; }

    /// <summary>The trimmed channel name.</summary>
    public required string Channel { get; init; }

    /// <summary>The Event the sale took place at, if any.</summary>
    public Guid? EventId { get; init; }

    /// <summary>The Location the stock is consumed from.</summary>
    public required Guid SourceLocationId { get; init; }

    /// <summary>The optional external reference.</summary>
    public string? ExternalReference { get; init; }

    /// <summary>The optional contact reference.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The payment method, or <see langword="null"/> when none was recorded.</summary>
    public PaymentMethod? PaymentMethod { get; init; }

    /// <summary>The rounded totals.</summary>
    public required SaleTotals Totals { get; init; }

    /// <summary>The lines, in submitted order.</summary>
    public required IReadOnlyList<NewSaleLine> Lines { get; init; }
}

/// <summary>
/// Reads the Event facts a sale depends on and writes the sale. The store decides nothing about whether a sale is
/// allowed. The use case decides, then calls the store inside a transaction it owns.
/// </summary>
public interface ISaleStore
{
    /// <summary>Gets the status and Event Location of an Event.</summary>
    /// <param name="eventId">The Event identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The facts, or <see langword="null"/> when the Event does not exist.</returns>
    Task<SaleEventFacts?> GetEventAsync(Guid eventId, CancellationToken cancellationToken);

    /// <summary>Gets the status of the Event that owns a Location, when the Location is an Event Location.</summary>
    /// <param name="locationId">The Location identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The Event status, or <see langword="null"/> when the Location is not an Event Location.</returns>
    Task<EventStatus?> GetEventStatusAtLocationAsync(Guid locationId, CancellationToken cancellationToken);

    /// <summary>
    /// Writes the sale: it claims each serialized piece, records the Sale movement through the stock command service,
    /// and inserts the Sale and its lines with the cost snapshots left empty. It must run inside a transaction owned by
    /// the caller, which rolls back every write when this method returns a failure.
    /// </summary>
    /// <param name="record">The validated sale.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The new sale identifier, or a failure: <see cref="ErrorCode.InsufficientStock"/>,
    /// <see cref="ErrorCode.SerializedPieceUnavailable"/>, <see cref="ErrorCode.ArchivedRecord"/>,
    /// <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.Validation"/>, or <see cref="ErrorCode.StaleVersion"/>.
    /// </returns>
    Task<Result<Guid>> RecordAsync(NewSaleRecord record, ActorContext actor, CancellationToken cancellationToken);
}
