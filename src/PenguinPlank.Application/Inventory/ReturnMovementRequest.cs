namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The inputs for a Return movement that restores returned stock to a Location. Called by the sales
/// use case within its own transaction; it is not exposed as an endpoint.
/// </summary>
public sealed record ReturnMovementRequest
{
    /// <summary>The sale being returned against or reversed. Required and non-empty.</summary>
    public required Guid SaleId { get; init; }

    /// <summary>The Location whose balance increases. Required and non-empty.</summary>
    public required Guid DestinationLocationId { get; init; }

    /// <summary>The lines returned. Must contain at least one line.</summary>
    public required IReadOnlyList<StockLineRequest> Lines { get; init; }

    /// <summary>An optional free-text reason recorded on the movement.</summary>
    public string? Reason { get; init; }
}
