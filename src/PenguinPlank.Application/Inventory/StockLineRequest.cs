namespace PenguinPlank.Application.Inventory;

/// <summary>
/// One movement line in a stock command: a variant, an optional piece, and a positive whole quantity.
/// </summary>
/// <remarks>
/// An immutable value carried across the stock command boundary. <see cref="PieceId"/> is required
/// for serialized variants and must be absent for quantity-tracked variants; the command service
/// enforces that and the positive whole quantity rule (requirements 1.3, 1.11). This record carries
/// intent only and performs no I/O (coding-standards §1, §5).
/// </remarks>
public sealed record StockLineRequest
{
    /// <summary>The product variant being moved. Required and non-empty.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The individual piece being moved, for serialized variants.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The positive whole quantity moved. Serialized pieces always move a quantity of one.</summary>
    public required int Quantity { get; init; }
}
