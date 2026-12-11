using System.Globalization;
using PenguinPlank.Web.Markets;

namespace PenguinPlank.Web.Emphasis;

/// <summary>Chooses the badge text and tone for a reconciliation variance (requirements 2.1 and 2.2).</summary>
public static class ReconciliationTone
{
    /// <summary>Returns the variance badge.</summary>
    /// <param name="variance">Counted minus expected, or <see langword="null"/> when not counted.</param>
    /// <param name="isResolved">Whether an Owner resolved the non-zero variance.</param>
    /// <returns>The badge.</returns>
    public static StatusBadgeModel ForVariance(int? variance, bool isResolved) => variance switch
    {
        null => new StatusBadgeModel("Not counted", Tone.Warning),
        0 => new StatusBadgeModel("Matches", Tone.Success),
        _ when isResolved => new StatusBadgeModel(ReconciliationView.FormatVariance(variance) + " resolved", Tone.Neutral),
        < 0 => new StatusBadgeModel("Missing " + (-variance.Value).ToString(CultureInfo.InvariantCulture), Tone.Danger),
        _ => new StatusBadgeModel("Surplus " + variance.Value.ToString(CultureInfo.InvariantCulture), Tone.Warning),
    };
}
