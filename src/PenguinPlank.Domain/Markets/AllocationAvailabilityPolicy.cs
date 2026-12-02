using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Markets;

/// <summary>Guards allocations against eligible Available_Stock (requirements 7.2, 7.3).</summary>
public static class AllocationAvailabilityPolicy
{
    /// <summary>
    /// Requires a positive quantity whose total with allocations held by other Events does not exceed the
    /// eligible stock.
    /// </summary>
    /// <param name="requestedQuantity">The quantity requested for this allocation.</param>
    /// <param name="availableStock">The eligible Workshop stock for the variant, excluding Quarantine.</param>
    /// <param name="alreadyAllocatedByOthers">The active allocated quantity held by other allocations.</param>
    /// <returns>
    /// Success, a <see cref="ErrorCode.Validation"/> failure for a non-positive request, or an
    /// <see cref="ErrorCode.AllocationExceedsAvailability"/> failure naming the shortage.
    /// </returns>
    public static Result ValidateWithinAvailableStock(int requestedQuantity, int availableStock, int alreadyAllocatedByOthers)
    {
        if (requestedQuantity <= 0)
        {
            return Result.Failure(ErrorCode.Validation, "The allocated quantity must be a positive whole number.");
        }

        long shortage = (long)requestedQuantity + alreadyAllocatedByOthers - availableStock;
        return shortage > 0
            ? Result.Failure(
                ErrorCode.AllocationExceedsAvailability,
                $"The allocation exceeds the available stock by {shortage}.")
            : Result.Success();
    }
}
