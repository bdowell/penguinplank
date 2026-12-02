using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Domain.Dashboard;

/// <summary>A packing line of an upcoming Event, with the stock available to pack it.</summary>
/// <param name="PackingItemId">The packing line id.</param>
/// <param name="EventId">The owning Event id.</param>
/// <param name="Kind">The kind of item.</param>
/// <param name="PlannedQuantity">The planned quantity.</param>
/// <param name="PackedQuantity">The quantity packed so far.</param>
/// <param name="EligibleAvailableStock">The eligible Workshop stock still available (zero for lines with no stock).</param>
/// <param name="IsChecked">The checklist state.</param>
public sealed record PackingAttentionInput(
    Guid PackingItemId,
    Guid EventId,
    PackingItemKind Kind,
    int PlannedQuantity,
    int PackedQuantity,
    int EligibleAvailableStock,
    bool IsChecked);

/// <summary>A product packing line that cannot be fully packed from available stock.</summary>
/// <param name="PackingItemId">The packing line id.</param>
/// <param name="EventId">The owning Event id.</param>
/// <param name="ShortageQuantity">The positive shortage.</param>
public sealed record PackingShortage(Guid PackingItemId, Guid EventId, int ShortageQuantity);

/// <summary>Selects the packing items that need attention on the dashboard (requirements 13.4, 13.5).</summary>
public static class PackingAttentionPolicy
{
    /// <summary>
    /// Returns the product lines with a positive shortage, using <see cref="PackingShortagePolicy"/>.
    /// Consumable and Equipment lines hold no stock, so they never produce a stock shortage.
    /// </summary>
    /// <param name="items">The packing lines of the upcoming Events.</param>
    /// <returns>The shortages, ordered by Event id then packing line id.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="items"/> is null.</exception>
    public static IReadOnlyList<PackingShortage> FindShortages(IEnumerable<PackingAttentionInput> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        return items
            .Where(item => item.Kind == PackingItemKind.Product)
            .Select(item => new PackingShortage(
                item.PackingItemId,
                item.EventId,
                PackingShortagePolicy.CalculateShortage(item.PlannedQuantity, item.PackedQuantity, item.EligibleAvailableStock)))
            .Where(shortage => shortage.ShortageQuantity > 0)
            .OrderBy(shortage => shortage.EventId)
            .ThenBy(shortage => shortage.PackingItemId)
            .ToList();
    }

    /// <summary>Returns the Equipment lines that are not checked (missing Equipment).</summary>
    /// <param name="items">The packing lines of the upcoming Events.</param>
    /// <returns>The unchecked Equipment lines, ordered by Event id then packing line id.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="items"/> is null.</exception>
    public static IReadOnlyList<PackingAttentionInput> FindMissingEquipment(IEnumerable<PackingAttentionInput> items) =>
        FindUnchecked(items, PackingItemKind.Equipment);

    /// <summary>Returns the Consumable lines that are not checked (unpacked Consumables).</summary>
    /// <param name="items">The packing lines of the upcoming Events.</param>
    /// <returns>The unchecked Consumable lines, ordered by Event id then packing line id.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="items"/> is null.</exception>
    public static IReadOnlyList<PackingAttentionInput> FindUnpackedConsumables(IEnumerable<PackingAttentionInput> items) =>
        FindUnchecked(items, PackingItemKind.Consumable);

    private static List<PackingAttentionInput> FindUnchecked(IEnumerable<PackingAttentionInput> items, PackingItemKind kind)
    {
        ArgumentNullException.ThrowIfNull(items);

        return items
            .Where(item => item.Kind == kind && !item.IsChecked)
            .OrderBy(item => item.EventId)
            .ThenBy(item => item.PackingItemId)
            .ToList();
    }
}
