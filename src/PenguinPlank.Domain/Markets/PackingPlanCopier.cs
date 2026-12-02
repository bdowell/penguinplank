namespace PenguinPlank.Domain.Markets;

/// <summary>One line of an Event packing plan, before it is given an identifier and stored.</summary>
/// <param name="Kind">The item kind.</param>
/// <param name="ReferenceId">The referenced ProductVariant or EventEquipment; <see langword="null"/> for a Consumable.</param>
/// <param name="DisplayName">The Consumable's name; <see langword="null"/> for the other kinds.</param>
/// <param name="PlannedQuantity">The planned whole-unit quantity.</param>
/// <param name="Instructions">The packing instructions copied from the template, or <see langword="null"/>.</param>
/// <param name="ActualQuantity">The packed quantity. Always zero on a new line.</param>
/// <param name="IsChecked">Whether the line is checked off. Always <see langword="false"/> on a new line.</param>
public sealed record PackingPlanLine(
    PackingItemKind Kind,
    Guid? ReferenceId,
    string? DisplayName,
    int PlannedQuantity,
    string? Instructions,
    int ActualQuantity,
    bool IsChecked);

/// <summary>
/// Copies packing template items into the lines of an Event packing plan (requirement 6.9). The copy is pure.
/// </summary>
/// <remarks>
/// A copied line holds its own values and no reference to the template it came from, so a later edit of the
/// template cannot change the plan. Every line starts unpacked and unchecked.
/// </remarks>
public static class PackingPlanCopier
{
    /// <summary>Copies template items into plan lines, keeping their order, kinds and quantities.</summary>
    /// <param name="templateItems">The validated template items.</param>
    /// <returns>One new line per template item.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="templateItems"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<PackingPlanLine> Copy(IReadOnlyList<PackingItemDetails> templateItems)
    {
        ArgumentNullException.ThrowIfNull(templateItems);

        return
        [
            .. templateItems.Select(item => new PackingPlanLine(
                item.Kind,
                item.ReferenceId,
                item.DisplayName,
                item.PlannedQuantity,
                item.Instructions,
                ActualQuantity: 0,
                IsChecked: false)),
        ];
    }
}
