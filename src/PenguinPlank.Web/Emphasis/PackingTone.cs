using System.Globalization;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Markets;

namespace PenguinPlank.Web.Emphasis;

/// <summary>Chooses the quantity and problem badges for a packing line (requirements 3.1, 3.6 and 3.7).</summary>
public static class PackingTone
{
    /// <summary>The kind label of a reusable equipment line, which has no quantity badge.</summary>
    public const string EquipmentKind = "Equipment";

    /// <summary>Returns the quantity badge for a Product or Consumable line on the Event details packing block.</summary>
    /// <param name="item">The packing line.</param>
    /// <returns>The badge, or <see langword="null"/> for an Equipment line.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is <see langword="null"/>.</exception>
    public static StatusBadgeModel? ForQuantity(EventPackingItemResponse item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return ForQuantity(item.Kind, item.PlannedQuantity, item.ActualQuantity);
    }

    /// <summary>Returns the quantity badge for a Product or Consumable line on the packing list page.</summary>
    /// <param name="line">The Packing_List line.</param>
    /// <returns>The badge, or <see langword="null"/> for an Equipment line.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="line"/> is <see langword="null"/>.</exception>
    public static StatusBadgeModel? ForQuantity(PackingListLineResponse line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return ForQuantity(line.Kind, line.PlannedQuantity, line.PackedQuantity);
    }

    /// <summary>
    /// Returns one badge per problem on a Packing_List line, in the order of
    /// <see cref="PackingListView.DescribeProblems"/>: shortage, missing equipment, unfinished product.
    /// </summary>
    /// <param name="line">The Packing_List line.</param>
    /// <returns>Danger badges for a shortage or missing equipment, a Warning badge for an unfinished product; empty when the line has no problem.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="line"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<StatusBadgeModel> ForProblems(PackingListLineResponse line)
    {
        ArgumentNullException.ThrowIfNull(line);

        List<StatusBadgeModel> badges = [];
        if (line.ShortageQuantity > 0)
        {
            badges.Add(new StatusBadgeModel(
                string.Create(CultureInfo.InvariantCulture, $"Short {line.ShortageQuantity}"),
                Tone.Danger));
        }

        if (line.IsMissingEquipment)
        {
            badges.Add(new StatusBadgeModel("Missing equipment", Tone.Danger));
        }

        if (line.IsUnfinishedProduct)
        {
            badges.Add(new StatusBadgeModel("Unfinished", Tone.Warning));
        }

        return badges;
    }

    private static StatusBadgeModel? ForQuantity(string kind, int plannedQuantity, int packedQuantity)
    {
        if (string.Equals(kind, EquipmentKind, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        int remaining = PackingQuantities.RemainingToPack(plannedQuantity, packedQuantity);
        return remaining > 0
            ? new StatusBadgeModel(remaining.ToString(CultureInfo.InvariantCulture) + " left to pack", Tone.Warning)
            : new StatusBadgeModel("Fully packed", Tone.Success);
    }
}
