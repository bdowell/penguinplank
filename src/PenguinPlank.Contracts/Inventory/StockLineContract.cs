namespace PenguinPlank.Contracts.Inventory;

/// <summary>One line of a stock command request body: a variant, an optional piece, and a positive whole quantity.</summary>
public sealed record StockLineContract
{
    /// <summary>The product variant being moved.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The individual piece being moved, for serialized variants.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The positive whole quantity moved.</summary>
    public required int Quantity { get; init; }
}
