using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Inventory;

/// <summary>
/// Guards serialized-piece movements (requirements 1.11, 1.12): a piece may only leave its current location.
/// </summary>
public static class PieceLocationPolicy
{
    /// <summary>
    /// Validates that the movement source equals the piece's current location.
    /// </summary>
    /// <param name="pieceCurrentLocationId">The piece's current location, or null when it has none.</param>
    /// <param name="movementSourceLocationId">The movement's source location.</param>
    /// <returns>
    /// Success on a match; otherwise a <see cref="ErrorCode.SerializedPieceUnavailable"/> failure.
    /// </returns>
    public static Result ValidateSourceMatchesCurrentLocation(Guid? pieceCurrentLocationId, Guid movementSourceLocationId) =>
        pieceCurrentLocationId == movementSourceLocationId
            ? Result.Success()
            : Result.Failure(
                ErrorCode.SerializedPieceUnavailable,
                "The piece's current location differs from the movement source location.");
}
