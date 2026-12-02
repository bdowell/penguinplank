namespace PenguinPlank.Contracts.Inventory;

/// <summary>The request body for an Owner stock adjustment. The <c>Idempotency-Key</c> travels as a header.</summary>
public sealed record AdjustStockContract
{
    /// <summary>The Location whose balance is adjusted.</summary>
    public required Guid LocationId { get; init; }

    /// <summary>The product variant adjusted.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The individual piece adjusted, for serialized variants.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The signed whole quantity to apply: positive increases, negative decreases.</summary>
    public required int SignedQuantity { get; init; }

    /// <summary>The required, non-empty reason for the adjustment.</summary>
    public required string Reason { get; init; }
}
