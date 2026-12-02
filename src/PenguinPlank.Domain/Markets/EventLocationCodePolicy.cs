using System.Globalization;

namespace PenguinPlank.Domain.Markets;

/// <summary>Derives the business code of an Event's Location (requirement 6.4).</summary>
/// <remarks>
/// The code is derived from the trailing (random) digits of the Event identifier, so it is unique for each Event without a lookup and the same
/// Event always yields the same code. The unique index on <c>Locations.LocationCode</c> is the final guard.
/// </remarks>
public static class EventLocationCodePolicy
{
    /// <summary>The prefix of every Event Location code.</summary>
    public const string Prefix = "EVT-";

    private const int IdentifierCharacters = 12;

    /// <summary>Builds the Location code for an Event.</summary>
    /// <param name="eventId">The Event identifier.</param>
    /// <returns>A code such as <c>EVT-0A1B2C3D4E5F</c>.</returns>
    public static string ForEvent(Guid eventId)
    {
        string digits = eventId.ToString("N", CultureInfo.InvariantCulture).ToUpperInvariant();
        return Prefix + digits[^IdentifierCharacters..];
    }
}
