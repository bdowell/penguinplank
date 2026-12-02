namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The inputs for a Correction movement that resolves a reconciliation variance. Called by the
/// event close use case; it is not exposed as an endpoint.
/// </summary>
public sealed record CorrectionRequest
{
    /// <summary>The Location whose balance is corrected. Required and non-empty.</summary>
    public required Guid LocationId { get; init; }

    /// <summary>The product variant corrected. Required and non-empty.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The individual piece corrected, for serialized variants.</summary>
    public Guid? PieceId { get; init; }

    /// <summary>The signed whole quantity to apply. Zero is rejected.</summary>
    public required int SignedQuantity { get; init; }

    /// <summary>The required, non-empty reason for the correction.</summary>
    public required string Reason { get; init; }
}
