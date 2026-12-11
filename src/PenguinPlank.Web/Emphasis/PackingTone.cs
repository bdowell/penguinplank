using System.Globalization;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Markets;

namespace PenguinPlank.Web.Emphasis;

/// <summary>Chooses the quantity badge for a packing line (requirement 3.1).</summary>
public static class PackingTone
{
    /// <summary>The kind label of a reusable equipment line, which has no quantity badge.</summary>
    public const string EquipmentKind = "Equipment";

    /// <summary>Returns the quantity badge for a Product or Consumable line.</summary>
    /// <param name="item">The packing line.</param>
    /// <returns>The badge, or <see langword="null"/> for an Equipment line.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is <see langword="null"/>.</exception>
    public static StatusBadgeModel? ForQuantity(EventPackingItemResponse item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (string.Equals(item.Kind, EquipmentKind, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        int remaining = PackingQuantities.RemainingToPack(item.PlannedQuantity, item.ActualQuantity);
        return remaining > 0
            ? new StatusBadgeModel(remaining.ToString(CultureInfo.InvariantCulture) + " left to pack", Tone.Warning)
            : new StatusBadgeModel("Fully packed", Tone.Success);
    }
}
