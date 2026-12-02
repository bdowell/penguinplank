using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Markets;

/// <summary>Decides whether a pack command quantity is packable (requirement 8.3).</summary>
public static class PackQuantityPolicy
{
    /// <summary>
    /// Requires a positive quantity that does not exceed the remaining allocation, the available Workshop stock,
    /// or the remaining planned quantity.
    /// </summary>
    /// <param name="requestedQuantity">The quantity to pack.</param>
    /// <param name="remainingAllocation">The allocation quantity not yet packed.</param>
    /// <param name="availableWorkshopStock">The Workshop stock available to transfer.</param>
    /// <param name="remainingPlanned">The planned quantity not yet packed.</param>
    /// <returns>
    /// Success, a <see cref="ErrorCode.Validation"/> failure, an
    /// <see cref="ErrorCode.AllocationExceedsAvailability"/> failure, or an
    /// <see cref="ErrorCode.InsufficientStock"/> failure.
    /// </returns>
    public static Result ValidatePackable(
        int requestedQuantity,
        int remainingAllocation,
        int availableWorkshopStock,
        int remainingPlanned)
    {
        if (requestedQuantity <= 0)
        {
            return Result.Failure(ErrorCode.Validation, "The pack quantity must be a positive whole number.");
        }

        if (requestedQuantity > remainingPlanned)
        {
            return Result.Failure(ErrorCode.Validation, "The pack quantity exceeds the remaining planned quantity.");
        }

        if (requestedQuantity > remainingAllocation)
        {
            return Result.Failure(
                ErrorCode.AllocationExceedsAvailability,
                "The pack quantity exceeds the remaining allocation.");
        }

        return requestedQuantity > availableWorkshopStock
            ? Result.Failure(ErrorCode.InsufficientStock, "The pack quantity exceeds the available workshop stock.")
            : Result.Success();
    }
}
