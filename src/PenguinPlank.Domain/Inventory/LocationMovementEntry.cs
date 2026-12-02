namespace PenguinPlank.Domain.Inventory;

/// <summary>
/// The total quantity of one movement type that entered or left a single Location, for one variant.
/// </summary>
/// <param name="MovementType">The kind of ledger movement.</param>
/// <param name="IsIncoming"><see langword="true"/> when the Location was the destination; <see langword="false"/> when it was the source.</param>
/// <param name="Quantity">The positive whole-unit quantity moved.</param>
public sealed record LocationMovementEntry(MovementType MovementType, bool IsIncoming, int Quantity);
