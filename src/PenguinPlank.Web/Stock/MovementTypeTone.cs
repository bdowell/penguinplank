using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.Web.Stock;

/// <summary>Chooses the status badge for a movement type on the Movements view (requirement 4.1).</summary>
public static class MovementTypeTone
{
    /// <summary>The badge text when the movement type is missing.</summary>
    public const string UnknownText = "Unknown";

    private static readonly Dictionary<string, StatusBadgeModel> s_badges = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Receipt"] = new StatusBadgeModel("Receipt", Tone.Success),
        ["Return"] = new StatusBadgeModel("Return", Tone.Success),
        ["Sale"] = new StatusBadgeModel("Sale", Tone.Info),
        ["Transfer"] = new StatusBadgeModel("Transfer", Tone.Neutral),
        ["Damage"] = new StatusBadgeModel("Damage", Tone.Warning),
        ["Donation"] = new StatusBadgeModel("Donation", Tone.Warning),
        ["Correction"] = new StatusBadgeModel("Correction", Tone.Neutral),
    };

    /// <summary>Returns the badge for a movement type, matched trimmed and ignoring case.</summary>
    /// <param name="type">The movement type as the server sends it.</param>
    /// <returns>
    /// Success for Receipt and Return, Info for Sale, Warning for Damage and Donation, Neutral for Transfer and Correction;
    /// an unrecognised type in Neutral with its trimmed text, or <see cref="UnknownText"/> when blank.
    /// </returns>
    public static StatusBadgeModel For(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            return new StatusBadgeModel(UnknownText, Tone.Neutral);
        }
        string trimmed = type.Trim();
        return s_badges.TryGetValue(trimmed, out StatusBadgeModel? badge) ? badge : new StatusBadgeModel(trimmed, Tone.Neutral);
    }
}
