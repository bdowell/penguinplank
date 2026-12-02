namespace PenguinPlank.Contracts.Inventory;

/// <summary>
/// The request body for receiving stock at a Location. The required <c>Idempotency-Key</c> travels
/// as an HTTP header, not in the body.
/// </summary>
public sealed record ReceiveStockContract
{
    /// <summary>The Location whose balance increases.</summary>
    public required Guid LocationId { get; init; }

    /// <summary>The lines received. At least one is required.</summary>
    public required IReadOnlyList<StockLineContract> Lines { get; init; }

    /// <summary>An optional free-text reason or note.</summary>
    public string? Reason { get; init; }
}
