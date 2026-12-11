using PenguinPlank.Contracts.Markets;

namespace PenguinPlank.Web.Markets;

/// <summary>Quantity arithmetic for packing lines shown in the browser.</summary>
public static class PackingQuantities
{
    /// <summary>The kind label of a product line, which is packed by a stock transfer.</summary>
    public const string ProductKind = "Product";

    private const string ReservedState = "Reserved";
    private const string FulfilledState = "Fulfilled";

    /// <summary>Gets the units of a line still to be packed.</summary>
    /// <param name="plannedQuantity">The planned quantity.</param>
    /// <param name="packedQuantity">The packed quantity.</param>
    /// <returns>The remaining units, never negative.</returns>
    public static int RemainingToPack(int plannedQuantity, int packedQuantity) =>
        Math.Max(0, plannedQuantity - packedQuantity);

    /// <summary>Gets the reserved pieces of a variant, the candidates for a serialized pack.</summary>
    /// <param name="allocations">The Event's allocations.</param>
    /// <param name="variantId">The variant of the packing line.</param>
    /// <returns>The piece ids of reserved piece allocations.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="allocations"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<Guid> ReservedPieces(IEnumerable<AllocationResponse> allocations, Guid variantId)
    {
        ArgumentNullException.ThrowIfNull(allocations);
        return
        [
            .. allocations
                .Where(a => a.VariantId == variantId && a.PieceId is not null && a.State == ReservedState)
                // The Where above keeps only allocations with a piece.
                .Select(a => a.PieceId!.Value),
        ];
    }

    /// <summary>Gets the fulfilled (packed) pieces of a variant, the candidates for a return.</summary>
    /// <param name="allocations">The Event's allocations.</param>
    /// <param name="variantId">The variant.</param>
    /// <returns>The piece ids of fulfilled piece allocations.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="allocations"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<Guid> PackedPieces(IEnumerable<AllocationResponse> allocations, Guid variantId)
    {
        ArgumentNullException.ThrowIfNull(allocations);
        return
        [
            .. allocations
                .Where(a => a.VariantId == variantId && a.PieceId is not null && a.State == FulfilledState)
                // The Where above keeps only allocations with a piece.
                .Select(a => a.PieceId!.Value),
        ];
    }
}
