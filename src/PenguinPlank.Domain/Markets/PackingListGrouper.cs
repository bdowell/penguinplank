namespace PenguinPlank.Domain.Markets;

/// <summary>A packing line to place on a Packing_List.</summary>
/// <param name="PackingItemId">The packing line id.</param>
/// <param name="Kind">The kind of item.</param>
/// <param name="PlannedQuantity">The planned quantity.</param>
/// <param name="AllocatedQuantity">The quantity allocated to the Event (zero when the line has no allocation).</param>
/// <param name="PackedQuantity">The quantity packed so far.</param>
/// <param name="EligibleAvailableStock">The eligible Workshop stock still available (zero for lines with no stock).</param>
/// <param name="IsChecked">The checklist state.</param>
public sealed record PackingListLineInput(
    Guid PackingItemId,
    PackingItemKind Kind,
    int PlannedQuantity,
    int AllocatedQuantity,
    int PackedQuantity,
    int EligibleAvailableStock,
    bool IsChecked);

/// <summary>A Packing_List line with its attention flags (requirements 14.1, 14.2).</summary>
/// <param name="Line">The line.</param>
/// <param name="ShortageQuantity">The product shortage, zero for other kinds or when none.</param>
/// <param name="IsMissingEquipment">Whether an Equipment line is unchecked.</param>
/// <param name="IsUnfinishedProduct">Whether a product line is packed below its planned quantity.</param>
public sealed record PackingListLine(
    PackingListLineInput Line,
    int ShortageQuantity,
    bool IsMissingEquipment,
    bool IsUnfinishedProduct);

/// <summary>The lines of one kind on a Packing_List.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Lines">The lines of that kind.</param>
public sealed record PackingListGroup(PackingItemKind Kind, IReadOnlyList<PackingListLine> Lines);

/// <summary>Groups packing lines by kind and flags shortages, missing Equipment and unfinished products.</summary>
public static class PackingListGrouper
{
    /// <summary>
    /// Returns one group per kind in the order Product, Consumable, Equipment, each present even when empty.
    /// Lines keep their input order within a group.
    /// </summary>
    /// <param name="lines">The packing lines of an Event.</param>
    /// <returns>The three groups.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="lines"/> is null.</exception>
    public static IReadOnlyList<PackingListGroup> Group(IEnumerable<PackingListLineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        List<PackingListLineInput> materialized = lines.ToList();
        PackingItemKind[] kinds = [PackingItemKind.Product, PackingItemKind.Consumable, PackingItemKind.Equipment];

        return kinds
            .Select(kind => new PackingListGroup(
                kind,
                materialized.Where(line => line.Kind == kind).Select(Flag).ToList()))
            .ToList();
    }

    private static PackingListLine Flag(PackingListLineInput line)
    {
        bool isProduct = line.Kind == PackingItemKind.Product;
        int shortage = isProduct
            ? PackingShortagePolicy.CalculateShortage(line.PlannedQuantity, line.PackedQuantity, line.EligibleAvailableStock)
            : 0;

        return new PackingListLine(
            line,
            shortage,
            IsMissingEquipment: line.Kind == PackingItemKind.Equipment && !line.IsChecked,
            IsUnfinishedProduct: isProduct && line.PackedQuantity < line.PlannedQuantity);
    }
}
