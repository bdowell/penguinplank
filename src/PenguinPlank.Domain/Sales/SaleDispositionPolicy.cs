using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Sales;

/// <summary>
/// Enforces that a serialized piece has at most one active Sold disposition (requirement 9.11).
/// </summary>
public static class SaleDispositionPolicy
{
    /// <summary>
    /// Validates that a serialized piece can be sold, given the dispositions of its other sale records.
    /// A piece that is currently Sold cannot be sold again; a Returned or never-sold piece can.
    /// </summary>
    /// <param name="currentDisposition">The piece's current sale disposition.</param>
    /// <returns>Success, or <see cref="ErrorCode.SerializedPieceUnavailable"/>.</returns>
    public static Result ValidateCanSell(SaleDisposition currentDisposition) =>
        currentDisposition == SaleDisposition.Sold
            ? Result.Failure(ErrorCode.SerializedPieceUnavailable, "The serialized piece is already sold.")
            : Result.Success();

    /// <summary>
    /// Validates that a set of dispositions for one piece holds no more than one active Sold entry.
    /// </summary>
    /// <param name="activeDispositions">The dispositions of the piece's active sale records.</param>
    /// <returns>Success, or <see cref="ErrorCode.SerializedPieceUnavailable"/>.</returns>
    public static Result ValidateSingleActiveSold(IEnumerable<SaleDisposition> activeDispositions)
    {
        ArgumentNullException.ThrowIfNull(activeDispositions);

        return activeDispositions.Count(disposition => disposition == SaleDisposition.Sold) > 1
            ? Result.Failure(ErrorCode.SerializedPieceUnavailable, "A serialized piece can have only one active sale.")
            : Result.Success();
    }
}
