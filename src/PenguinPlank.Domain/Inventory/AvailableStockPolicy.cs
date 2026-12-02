namespace PenguinPlank.Domain.Inventory;

/// <summary>
/// Calculates Available_Stock at the Workshop Location (requirement 7.2).
/// </summary>
public static class AvailableStockPolicy
{
    /// <summary>
    /// Returns the workshop balance minus active allocated quantity, never below zero.
    /// </summary>
    /// <param name="workshopBalance">
    /// The eligible Workshop quantity; the caller excludes quantity held in Quarantine Locations.
    /// </param>
    /// <param name="activeAllocatedQuantity">The sum of active allocations across all Events.</param>
    /// <returns>The quantity available to allocate or transfer.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An input is negative.</exception>
    public static int CalculateAvailable(int workshopBalance, int activeAllocatedQuantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(workshopBalance);
        ArgumentOutOfRangeException.ThrowIfNegative(activeAllocatedQuantity);

        return Math.Max(0, workshopBalance - activeAllocatedQuantity);
    }
}
