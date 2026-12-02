namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The inputs for an Owner stock adjustment, recorded as a Correction movement (requirement 2.3).
/// </summary>
/// <remarks>
/// The quantity is signed: positive increases the balance, negative decreases it. A non-empty
/// <see cref="Reason"/> is required (requirement 2.5). Owner-only authorization is enforced by the
/// use case, not by this record (requirement 2.4).
/// </remarks>
public sealed record AdjustStockRequest
{
    /// <summary>The Location whose balance is adjusted. Required and non-empty.</summary>
    public required Guid LocationId { get; init; }

    /// <summary>The product variant adjusted. Required and non-empty.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The individual piece adjusted, for serialized variants.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The signed whole quantity to apply. Zero is rejected.</summary>
    public required int SignedQuantity { get; init; }

    /// <summary>The required, non-empty reason for the adjustment.</summary>
    public required string Reason { get; init; }
}
