using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Application.Inventory;

/// <summary>
/// Pure shape validation for stock command inputs (requirements 1.3, 1.11). It checks only what the request
/// and the variant's tracking mode determine; whether a piece or balance exists is decided by the command
/// service against stored state.
/// </summary>
public static class StockCommandValidator
{
    /// <summary>The largest reason text accepted, matching the movement reason column.</summary>
    public const int MaximumReasonLength = 1000;

    /// <summary>Validates that a required location identifier is present.</summary>
    /// <param name="locationId">The location identifier.</param>
    /// <param name="fieldName">The field name used in the failure message.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateLocationId(Guid locationId, string fieldName) =>
        locationId == Guid.Empty
            ? Result.Failure(ErrorCode.Validation, $"{fieldName} is required.")
            : Result.Success();

    /// <summary>Validates that a transfer moves stock between two different locations.</summary>
    /// <param name="sourceLocationId">The source location.</param>
    /// <param name="destinationLocationId">The destination location.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateTransferLocations(Guid sourceLocationId, Guid destinationLocationId)
    {
        Result source = ValidateLocationId(sourceLocationId, "The source location");
        if (source.IsFailure)
        {
            return source;
        }

        Result destination = ValidateLocationId(destinationLocationId, "The destination location");
        if (destination.IsFailure)
        {
            return destination;
        }

        return sourceLocationId == destinationLocationId
            ? Result.Failure(ErrorCode.Validation, "A transfer requires different source and destination locations.")
            : Result.Success();
    }

    /// <summary>
    /// Validates the movement lines: at least one, each with a variant and a positive whole quantity, and no
    /// piece named twice.
    /// </summary>
    /// <param name="lines">The requested lines.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateLines(IReadOnlyList<StockLineRequest>? lines)
    {
        if (lines is null || lines.Count == 0)
        {
            return Result.Failure(ErrorCode.Validation, "At least one movement line is required.");
        }

        var seenPieces = new HashSet<Guid>();
        foreach (StockLineRequest line in lines)
        {
            if (line is null || line.VariantId == Guid.Empty)
            {
                return Result.Failure(ErrorCode.Validation, "Every movement line requires a variant.");
            }

            Result quantity = MovementQuantityPolicy.ValidateWholePositive(line.Quantity);
            if (quantity.IsFailure)
            {
                return quantity;
            }

            if (line.PieceId is Guid pieceId && !seenPieces.Add(pieceId))
            {
                return Result.Failure(ErrorCode.Validation, "A piece can appear on only one movement line.");
            }
        }

        return Result.Success();
    }

    /// <summary>
    /// Validates a line against its variant's tracking mode: a serialized variant moves exactly one named
    /// piece, and a quantity-tracked variant names no piece.
    /// </summary>
    /// <param name="trackingMode">The variant's tracking mode.</param>
    /// <param name="line">The requested line.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateLineForTrackingMode(TrackingMode trackingMode, StockLineRequest line)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (trackingMode == TrackingMode.Serialized)
        {
            if (line.PieceId is null || line.PieceId == Guid.Empty)
            {
                return Result.Failure(ErrorCode.Validation, "A serialized variant requires the piece to be named.");
            }

            return line.Quantity == 1
                ? Result.Success()
                : Result.Failure(ErrorCode.Validation, "A serialized piece moves with a quantity of one.");
        }

        return line.PieceId is null
            ? Result.Success()
            : Result.Failure(ErrorCode.Validation, "A quantity-tracked variant cannot name a piece.");
    }

    /// <summary>Validates a signed adjustment or correction: a variant, a non-zero quantity, and a reason.</summary>
    /// <param name="variantId">The variant adjusted.</param>
    /// <param name="signedQuantity">The signed whole quantity.</param>
    /// <param name="reason">The reason text.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateSignedAdjustment(Guid variantId, int signedQuantity, string? reason)
    {
        if (variantId == Guid.Empty)
        {
            return Result.Failure(ErrorCode.Validation, "A variant is required.");
        }

        if (signedQuantity == 0 || signedQuantity == int.MinValue)
        {
            return Result.Failure(ErrorCode.Validation, "A signed quantity must be non-zero.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result.Failure(ErrorCode.Validation, "A reason is required.");
        }

        return ValidateReasonLength(reason);
    }

    /// <summary>Validates that an optional reason fits the movement reason column.</summary>
    /// <param name="reason">The optional reason text.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateReasonLength(string? reason) =>
        reason is not null && reason.Length > MaximumReasonLength
            ? Result.Failure(ErrorCode.Validation, $"A reason can be at most {MaximumReasonLength} characters.")
            : Result.Success();

    /// <summary>Validates that a removal movement is a Damage or a Donation.</summary>
    /// <param name="movementType">The requested movement type.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateRemovalType(MovementType movementType) =>
        movementType is MovementType.Damage or MovementType.Donation
            ? Result.Success()
            : Result.Failure(ErrorCode.Validation, "Only a damage or donation can be recorded as a removal.");
}
