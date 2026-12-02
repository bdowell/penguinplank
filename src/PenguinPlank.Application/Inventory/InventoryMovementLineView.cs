namespace PenguinPlank.Application.Inventory;

/// <summary>The read model for one line of an <see cref="InventoryMovementView"/>.</summary>
public sealed record InventoryMovementLineView
{
    /// <summary>The line's stable identifier.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The variant moved.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The piece moved, for serialized variants.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The positive whole quantity moved.</summary>
    public required int Quantity { get; init; }

    /// <summary>The cost carried on this line. Owner only; <see langword="null"/> for Staff (requirement 15.2).</summary>
    public decimal? CarriedCost { get; init; }
}
