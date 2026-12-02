namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The inputs for a Receipt movement that increases stock at one Location (requirement 2.1).
/// </summary>
public sealed record ReceiveStockRequest
{
    /// <summary>The Location whose balance increases. Required and non-empty.</summary>
    public required Guid LocationId { get; init; }

    /// <summary>The lines received. Must contain at least one line.</summary>
    public required IReadOnlyList<StockLineRequest> Lines { get; init; }

    /// <summary>An optional free-text reason or note recorded on the movement.</summary>
    public string? Reason { get; init; }
}
