namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The inputs for a Transfer movement that moves stock between two Locations in one transaction
/// (requirement 2.2).
/// </summary>
public sealed record TransferStockRequest
{
    /// <summary>The Location whose balance decreases. Required and non-empty.</summary>
    public required Guid SourceLocationId { get; init; }

    /// <summary>The Location whose balance increases. Required, non-empty, and different from the source.</summary>
    public required Guid DestinationLocationId { get; init; }

    /// <summary>The lines transferred. Must contain at least one line.</summary>
    public required IReadOnlyList<StockLineRequest> Lines { get; init; }

    /// <summary>An optional free-text reason or note recorded on the movement.</summary>
    public string? Reason { get; init; }
}
