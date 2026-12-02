using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Sales;

/// <summary>
/// Decides whether the money and quantity of a sale line are acceptable (requirements 9.6, 9.10).
/// </summary>
public static class SaleLineValidationPolicy
{
    /// <summary>
    /// Rejects a non-positive quantity, any negative money amount, and a line discount that exceeds the
    /// line gross (<paramref name="unitPrice"/> multiplied by <paramref name="quantity"/>).
    /// </summary>
    /// <param name="unitPrice">The unit price in USD.</param>
    /// <param name="lineDiscount">The discount applied to the whole line in USD.</param>
    /// <param name="tax">The tax charged on the line in USD.</param>
    /// <param name="quantity">The quantity sold.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result Validate(decimal unitPrice, decimal lineDiscount, decimal tax, int quantity)
    {
        if (quantity <= 0)
        {
            return Result.Failure(ErrorCode.Validation, "A sale line quantity must be a positive whole number.");
        }

        if (unitPrice < 0m || lineDiscount < 0m || tax < 0m)
        {
            return Result.Failure(ErrorCode.Validation, "Sale line price, discount and tax must not be negative.");
        }

        decimal lineGross = unitPrice * quantity;
        if (lineDiscount > lineGross)
        {
            return Result.Failure(ErrorCode.Validation, "A sale line discount must not exceed the line total before discount.");
        }

        return Result.Success();
    }
}
