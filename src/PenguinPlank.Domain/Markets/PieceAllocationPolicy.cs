using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Markets;

/// <summary>Guards the allocation of one serialized ProductPiece (requirements 7.4, 7.5).</summary>
public static class PieceAllocationPolicy
{
    /// <summary>The only quantity an allocation of a single piece can hold.</summary>
    public const int PieceQuantity = 1;

    /// <summary>
    /// Requires a piece that is neither sold nor already held by an active allocation, and a quantity of one.
    /// </summary>
    /// <param name="requestedQuantity">The quantity requested for the allocation.</param>
    /// <param name="isSold">Whether the piece has an active Sold disposition.</param>
    /// <param name="hasActiveAllocation">Whether an active allocation across any Event already holds the piece.</param>
    /// <returns>
    /// Success, a <see cref="ErrorCode.Validation"/> failure when the quantity is not one, or an
    /// <see cref="ErrorCode.SerializedPieceUnavailable"/> failure when the piece is sold or already allocated.
    /// </returns>
    public static Result ValidateAllocatable(int requestedQuantity, bool isSold, bool hasActiveAllocation)
    {
        if (requestedQuantity != PieceQuantity)
        {
            return Result.Failure(ErrorCode.Validation, "An allocation of a single piece must have a quantity of 1.");
        }

        if (isSold)
        {
            return Result.Failure(ErrorCode.SerializedPieceUnavailable, "The piece is already sold.");
        }

        return hasActiveAllocation
            ? Result.Failure(ErrorCode.SerializedPieceUnavailable, "The piece already has an active allocation.")
            : Result.Success();
    }
}
