using PenguinPlank.Web.Markets;

namespace PenguinPlank.Web.Emphasis;

/// <summary>Chooses the badge text and tone for an Event status (requirements 5.1 and 5.2).</summary>
public static class EventStatusTone
{
    /// <summary>The badge text when the status is missing.</summary>
    public const string UnknownText = "Unknown";

    /// <summary>Returns the badge for <paramref name="status"/>, matching status names case-insensitively.</summary>
    /// <param name="status">The Event status label, for example <c>InProgress</c>.</param>
    /// <returns>The badge; an unknown status keeps its raw text in the Neutral tone.</returns>
    public static StatusBadgeModel For(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return new StatusBadgeModel(UnknownText, Tone.Neutral);
        }

        string trimmed = status.Trim();
        return Is(trimmed, EventStatusActions.Planned) ? new StatusBadgeModel(EventStatusActions.Planned, Tone.Neutral)
            : Is(trimmed, EventStatusActions.Applied) ? new StatusBadgeModel(EventStatusActions.Applied, Tone.Warning)
            : Is(trimmed, EventStatusActions.Accepted) ? new StatusBadgeModel(EventStatusActions.Accepted, Tone.Success)
            : Is(trimmed, EventStatusActions.InProgress) ? new StatusBadgeModel("In progress", Tone.Info)
            : Is(trimmed, EventStatusActions.Closed) ? new StatusBadgeModel(EventStatusActions.Closed, Tone.Neutral)
            : Is(trimmed, EventStatusActions.Canceled) ? new StatusBadgeModel(EventStatusActions.Canceled, Tone.Neutral)
            : new StatusBadgeModel(trimmed, Tone.Neutral);
    }

    private static bool Is(string status, string name) =>
        string.Equals(status, name, StringComparison.OrdinalIgnoreCase);
}
