namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The inputs for a Sale movement that removes sold stock from a Location. Called by the sales use
/// case within its own transaction; it is not exposed as an endpoint.
/// </summary>
public sealed record SaleMovementRequest
{
    /// <summary>The sale this movement belongs to. Required and non-empty.</summary>
    public required Guid SaleId { get; init; }

    /// <summary>The Location whose balance decreases. Required and non-empty.</summary>
    public required Guid SourceLocationId { get; init; }

    /// <summary>The lines sold. Must contain at least one line.</summary>
    public required IReadOnlyList<StockLineRequest> Lines { get; init; }
}
