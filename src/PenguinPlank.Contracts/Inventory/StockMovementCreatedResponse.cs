namespace PenguinPlank.Contracts.Inventory;

/// <summary>The response returned after a stock command succeeds, naming the ledger movement it wrote.</summary>
public sealed record StockMovementCreatedResponse
{
    /// <summary>The identifier of the newly recorded movement.</summary>
    public required Guid MovementId { get; init; }
}
