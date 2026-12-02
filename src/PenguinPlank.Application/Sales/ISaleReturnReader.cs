namespace PenguinPlank.Application.Sales;

/// <summary>
/// A stored return as read by a client. It carries no cost, margin, or profit, so Staff and Owner see the same fields
/// (requirement 9.14).
/// </summary>
public sealed record SaleReturnView
{
    /// <summary>The return identifier.</summary>
    public required Guid ReturnId { get; init; }

    /// <summary>The sale returned against.</summary>
    public required Guid SaleId { get; init; }

    /// <summary>The original sale line.</summary>
    public required Guid SaleLineId { get; init; }

    /// <summary>The stored return date.</summary>
    public required DateTimeOffset ReturnDate { get; init; }

    /// <summary>The whole-unit quantity returned.</summary>
    public required int Quantity { get; init; }

    /// <summary>The refund in USD.</summary>
    public required decimal RefundAmount { get; init; }

    /// <summary>The disposition name.</summary>
    public required string Disposition { get; init; }

    /// <summary>The Location that received the stock. <see langword="null"/> for a Scrap.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The reason, if one was recorded.</summary>
    public string? Reason { get; init; }

    /// <summary>The Return movement in the stock ledger. <see langword="null"/> for a Scrap.</summary>
    public Guid? MovementId { get; init; }

    /// <summary>The instant the return was recorded.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }
}

/// <summary>Reads returns as Application read models. No <c>IQueryable</c> or entity crosses this boundary.</summary>
public interface ISaleReturnReader
{
    /// <summary>Gets one return.</summary>
    /// <param name="returnId">The return identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The return, or <see langword="null"/> when it does not exist.</returns>
    Task<SaleReturnView?> GetAsync(Guid returnId, CancellationToken cancellationToken);
}
