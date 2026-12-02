namespace PenguinPlank.Contracts.Inventory;

/// <summary>The request body for transferring stock between two Locations. The <c>Idempotency-Key</c> travels as a header.</summary>
public sealed record TransferStockContract
{
    /// <summary>The Location whose balance decreases.</summary>
    public required Guid SourceLocationId { get; init; }

    /// <summary>The Location whose balance increases.</summary>
    public required Guid DestinationLocationId { get; init; }

    /// <summary>The lines transferred. At least one is required.</summary>
    public required IReadOnlyList<StockLineContract> Lines { get; init; }

    /// <summary>An optional free-text reason or note.</summary>
    public string? Reason { get; init; }
}
