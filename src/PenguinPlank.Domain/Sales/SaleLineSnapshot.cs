namespace PenguinPlank.Domain.Sales;

/// <summary>The sold and already-returned quantities of one sale line.</summary>
/// <param name="SoldQuantity">The quantity originally sold.</param>
/// <param name="ReturnedQuantity">The quantity already returned.</param>
public sealed record SaleLineSnapshot(int SoldQuantity, int ReturnedQuantity);
