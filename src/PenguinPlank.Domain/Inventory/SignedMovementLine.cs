namespace PenguinPlank.Domain.Inventory;

/// <summary>
/// One ledger line expressed as a signed quantity: positive adds to the balance, negative removes.
/// </summary>
/// <param name="MovementType">The type of the movement the line belongs to.</param>
/// <param name="SignedQuantity">The quantity change, positive for stock in and negative for stock out.</param>
public sealed record SignedMovementLine(MovementType MovementType, int SignedQuantity);

