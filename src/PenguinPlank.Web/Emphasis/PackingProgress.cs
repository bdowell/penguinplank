using System.Globalization;
using PenguinPlank.Contracts.Markets;

namespace PenguinPlank.Web.Emphasis;

/// <summary>Checklist progress of one packing section.</summary>
/// <param name="Checked">The number of checked-off lines.</param>
/// <param name="Total">The number of lines.</param>
/// <param name="Percent">The checked-off share from 0 to 100, rounded to the nearest whole percent.</param>
/// <param name="Tone">Success when every line is checked off, otherwise Info.</param>
/// <param name="Text">The progress text, for example <c>2 of 5 checked off</c>.</param>
public sealed record PackingProgressModel(int Checked, int Total, int Percent, Tone Tone, string Text);

/// <summary>Works out the checklist progress of a packing section (requirements 3.3, 3.4 and 3.7).</summary>
public static class PackingProgress
{
    private const int FullPercent = 100;

    /// <summary>Returns the progress of <paramref name="items"/> on the Event details packing block.</summary>
    /// <param name="items">The section's packing lines.</param>
    /// <returns>The progress; an empty section is 0 percent in the Info tone.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="items"/> is <see langword="null"/>.</exception>
    public static PackingProgressModel For(IEnumerable<EventPackingItemResponse> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return FromCheckedStates(items.Select(item => item.IsChecked));
    }

    /// <summary>Returns the progress of <paramref name="lines"/> on the packing list page.</summary>
    /// <param name="lines">The section's Packing_List lines.</param>
    /// <returns>The progress; an empty section is 0 percent in the Info tone.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="lines"/> is <see langword="null"/>.</exception>
    public static PackingProgressModel For(IEnumerable<PackingListLineResponse> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return FromCheckedStates(lines.Select(line => line.IsChecked));
    }

    private static PackingProgressModel FromCheckedStates(IEnumerable<bool> checkedStates)
    {
        int checkedCount = 0;
        int total = 0;
        foreach (bool isChecked in checkedStates)
        {
            total++;
            if (isChecked)
            {
                checkedCount++;
            }
        }

        // Round half up with integer arithmetic so the percentage never depends on floating-point error.
        int percent = total == 0 ? 0 : ((2 * FullPercent * checkedCount) + total) / (2 * total);
        Tone tone = total > 0 && checkedCount == total ? Tone.Success : Tone.Info;
        string text = string.Create(CultureInfo.InvariantCulture, $"{checkedCount} of {total} checked off");
        return new PackingProgressModel(checkedCount, total, percent, tone, text);
    }
}
