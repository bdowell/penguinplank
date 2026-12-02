using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Inventory;

/// <summary>
/// Decides whether a movement line quantity is acceptable (requirement 1.3): a positive whole number.
/// </summary>
public static class MovementQuantityPolicy
{
    /// <summary>
    /// Validates that <paramref name="quantity"/> is a positive whole number. Because the quantity is an
    /// <see cref="int"/>, fractional payloads must be rejected by the boundary before conversion; this
    /// overload also covers the decimal form via <see cref="ValidateWholePositive(decimal)"/>.
    /// </summary>
    /// <param name="quantity">The candidate movement line quantity.</param>
    /// <returns>Success when positive; otherwise a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateWholePositive(int quantity) =>
        quantity > 0
            ? Result.Success()
            : Result.Failure(ErrorCode.Validation, "A movement line quantity must be a positive whole number.");

    /// <summary>
    /// Validates a quantity received as a decimal payload: it must be positive, whole, and within the
    /// <see cref="int"/> range.
    /// </summary>
    /// <param name="quantity">The candidate movement line quantity.</param>
    /// <returns>Success when a positive whole number; otherwise a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result ValidateWholePositive(decimal quantity) =>
        quantity > 0m && quantity == decimal.Truncate(quantity) && quantity <= int.MaxValue
            ? Result.Success()
            : Result.Failure(ErrorCode.Validation, "A movement line quantity must be a positive whole number.");
}
