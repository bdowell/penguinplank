namespace PenguinPlank.Domain.Markets;

/// <summary>Converts an <see cref="EventStatus"/> to and from the label stored in <c>Events.Status</c>.</summary>
/// <remarks>
/// Phase A stored a free-form label, so a stored value that names no <see cref="EventStatus"/> reads as
/// <see cref="EventStatus.Planned"/>. The label is the enum member name, never its number.
/// </remarks>
public static class EventStatusNames
{
    /// <summary>The status given to a newly created Event.</summary>
    public const EventStatus InitialStatus = EventStatus.Planned;

    /// <summary>Gets the label stored for a status.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The member name, for example <c>InProgress</c>.</returns>
    public static string ToStored(EventStatus status) => status.ToString();

    /// <summary>Reads a stored label.</summary>
    /// <param name="stored">The stored label, or <see langword="null"/>.</param>
    /// <returns>The named status, or <see cref="EventStatus.Planned"/> when the label is missing or unknown.</returns>
    public static EventStatus FromStored(string? stored) =>
        TryParse(stored, out EventStatus status) ? status : InitialStatus;

    /// <summary>Parses a status name from a request, ignoring case and surrounding whitespace.</summary>
    /// <param name="value">The requested status name.</param>
    /// <param name="status">The parsed status when the name is defined.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> names a defined status.</returns>
    public static bool TryParse(string? value, out EventStatus status)
    {
        status = InitialStatus;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        // A bare number would parse as an enum value, so only names are accepted.
        string name = value.Trim();
        if (char.IsAsciiDigit(name[0]) || name[0] == '-')
        {
            return false;
        }

        if (Enum.TryParse(name, ignoreCase: true, out EventStatus parsed) && Enum.IsDefined(parsed))
        {
            status = parsed;
            return true;
        }

        return false;
    }
}
