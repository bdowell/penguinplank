namespace PenguinPlank.Application.Sales;

/// <summary>One compensating movement line of a reversal.</summary>
public sealed record SaleReversalLineView
{
    /// <summary>The variant restored.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The piece restored, for a serialized variant.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The whole-unit quantity restored.</summary>
    public required int Quantity { get; init; }
}

/// <summary>
/// A stored sale reversal as read by a client. It carries no cost, margin, or profit, so Staff and Owner see the same
/// fields.
/// </summary>
public sealed record SaleReversalView
{
    /// <summary>The identifier of the reversal sale.</summary>
    public required Guid ReversalId { get; init; }

    /// <summary>The original sale that was reversed.</summary>
    public required Guid OriginalSaleId { get; init; }

    /// <summary>The stored reversal date.</summary>
    public required DateTimeOffset ReversalDate { get; init; }

    /// <summary>The money taken back in USD, zero or negative.</summary>
    public required decimal Amount { get; init; }

    /// <summary>The Location the stock went back to. <see langword="null"/> when nothing was left to compensate.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The reason recorded on the compensating movement, if one was given.</summary>
    public string? Reason { get; init; }

    /// <summary>The compensating Return movement. <see langword="null"/> when nothing was left to compensate.</summary>
    public Guid? MovementId { get; init; }

    /// <summary>The instant the reversal was recorded.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The quantities put back, one per reversed sale line.</summary>
    public required IReadOnlyList<SaleReversalLineView> Lines { get; init; }
}

/// <summary>Reads reversals as Application read models. No <c>IQueryable</c> or entity crosses this boundary.</summary>
public interface ISaleReversalReader
{
    /// <summary>Gets one reversal.</summary>
    /// <param name="reversalId">The identifier of the reversal sale.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The reversal, or <see langword="null"/> when no reversal has that identifier.</returns>
    Task<SaleReversalView?> GetAsync(Guid reversalId, CancellationToken cancellationToken);
}
