using PenguinPlank.Application.Abstractions;

namespace PenguinPlank.Application.Sales;

/// <summary>One line of a stored sale.</summary>
public sealed record SaleLineView
{
    /// <summary>The sale line identifier.</summary>
    public required Guid SaleLineId { get; init; }

    /// <summary>The variant sold.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The piece sold, for a serialized variant.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The whole-unit quantity sold.</summary>
    public required int Quantity { get; init; }

    /// <summary>The unit price in USD.</summary>
    public required decimal UnitPrice { get; init; }

    /// <summary>The line discount in USD.</summary>
    public required decimal LineDiscount { get; init; }

    /// <summary>The recognized unit cost. Owner only, and <see langword="null"/> while cost is unknown.</summary>
    public decimal? CostSnapshot { get; init; }
}

/// <summary>A stored sale as read by a client. Cost fields are <see langword="null"/> unless the reader acted for an Owner.</summary>
public sealed record SaleView
{
    /// <summary>The sale identifier.</summary>
    public required Guid SaleId { get; init; }

    /// <summary>The sales channel.</summary>
    public required string Channel { get; init; }

    /// <summary>The Event the sale took place at, if any.</summary>
    public Guid? EventId { get; init; }

    /// <summary>The Location the stock was consumed from, read from the Sale movement.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The external reference, if any.</summary>
    public string? ExternalReference { get; init; }

    /// <summary>The contact reference, if any.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The stored sale date.</summary>
    public required DateTimeOffset SaleDate { get; init; }

    /// <summary>The subtotal before discounts and tax in USD.</summary>
    public required decimal Subtotal { get; init; }

    /// <summary>The total discount in USD.</summary>
    public required decimal DiscountTotal { get; init; }

    /// <summary>The tax charged in USD.</summary>
    public required decimal TaxTotal { get; init; }

    /// <summary>The processing fees in USD.</summary>
    public required decimal FeeTotal { get; init; }

    /// <summary>The grand total collected in USD.</summary>
    public required decimal GrandTotal { get; init; }

    /// <summary>The payment method name, or <see langword="null"/> when none was recorded.</summary>
    public string? PaymentMethod { get; init; }

    /// <summary>The identifier of the Sale movement in the stock ledger.</summary>
    public Guid? MovementId { get; init; }

    /// <summary>The recognized cost of goods. Owner only, and <see langword="null"/> while cost is unknown.</summary>
    public decimal? CostSnapshot { get; init; }

    /// <summary>The instant the sale was recorded.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The lines of the sale.</summary>
    public required IReadOnlyList<SaleLineView> Lines { get; init; }
}

/// <summary>Reads sales as Application read models. No <c>IQueryable</c> or entity crosses this boundary.</summary>
public interface ISaleReader
{
    /// <summary>Gets one sale with its lines.</summary>
    /// <param name="saleId">The sale identifier.</param>
    /// <param name="actor">The authenticated actor. Cost fields are read only for an Owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The sale, or <see langword="null"/> when it does not exist.</returns>
    Task<SaleView?> GetAsync(Guid saleId, ActorContext actor, CancellationToken cancellationToken);
}
