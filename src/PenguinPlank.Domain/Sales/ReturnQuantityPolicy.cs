using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Sales;

/// <summary>
/// Decides whether a return quantity stays within what was sold (requirement 10.2).
/// </summary>
public static class ReturnQuantityPolicy
{
    /// <summary>
    /// Rejects a non-positive request with <see cref="ErrorCode.Validation"/>, and a request that together
    /// with prior returns exceeds the sold quantity with <see cref="ErrorCode.ReturnExceedsSoldQuantity"/>.
    /// </summary>
    /// <param name="requestedReturnQuantity">The quantity being returned now.</param>
    /// <param name="alreadyReturnedQuantity">The quantity already returned on earlier returns.</param>
    /// <param name="originalSoldQuantity">The quantity originally sold on the line.</param>
    /// <returns>Success or a failure.</returns>
    public static Result ValidateWithinSoldQuantity(
        int requestedReturnQuantity,
        int alreadyReturnedQuantity,
        int originalSoldQuantity)
    {
        if (requestedReturnQuantity <= 0)
        {
            return Result.Failure(ErrorCode.Validation, "A return quantity must be a positive whole number.");
        }

        if (alreadyReturnedQuantity < 0 || originalSoldQuantity < 0)
        {
            return Result.Failure(ErrorCode.Validation, "Sold and returned quantities must not be negative.");
        }

        // Widen to long so the sum cannot overflow.
        return (long)alreadyReturnedQuantity + requestedReturnQuantity > originalSoldQuantity
            ? Result.Failure(ErrorCode.ReturnExceedsSoldQuantity, "The return quantity exceeds the quantity sold.")
            : Result.Success();
    }
}
