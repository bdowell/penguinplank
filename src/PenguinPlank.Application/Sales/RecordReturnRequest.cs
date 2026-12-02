namespace PenguinPlank.Application.Sales;

/// <summary>The inputs of a record-return command for one sale line.</summary>
/// <remarks>
/// Quantity, refund, and disposition are nullable or textual so a missing or unknown value reaches the use case and is
/// refused there as a validation failure, instead of silently becoming zero or a default (requirement 10.1).
/// </remarks>
public sealed record RecordReturnRequest
{
    /// <summary>The sale being returned against. Required and non-empty.</summary>
    public required Guid SaleId { get; init; }

    /// <summary>The original sale line being returned. Required and non-empty.</summary>
    public Guid? SaleLineId { get; init; }

    /// <summary>The positive whole-unit quantity returned. Required.</summary>
    public int? Quantity { get; init; }

    /// <summary>The refund for the line in USD. Required; send 0 for none.</summary>
    public decimal? RefundAmount { get; init; }

    /// <summary>The disposition name: <c>Restock</c>, <c>Quarantine</c>, or <c>Scrap</c>. Required.</summary>
    public string? Disposition { get; init; }

    /// <summary>The Workshop or Event Location a Restock goes to. Required for Restock and refused otherwise.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The reason. Required for Scrap and optional otherwise.</summary>
    public string? Reason { get; init; }
}
