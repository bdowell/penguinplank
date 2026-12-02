namespace PenguinPlank.Web.Markets;

/// <summary>One choice in a timezone dropdown.</summary>
/// <param name="Id">The IANA timezone id sent to the server, for example <c>America/Los_Angeles</c>.</param>
/// <param name="Label">The text shown to the user.</param>
public sealed record TimezoneOption(string Id, string Label);

/// <summary>A group of timezone choices shown under one heading in the dropdown.</summary>
/// <param name="Name">The group heading.</param>
/// <param name="Options">The choices in display order.</param>
public sealed record TimezoneOptionGroup(string Name, IReadOnlyList<TimezoneOption> Options);

/// <summary>
/// Builds the timezone dropdown choices: the common United States zones first, then every other IANA zone the
/// runtime knows, alphabetically. The business timezone is the default for new Events.
/// </summary>
public static class TimezoneOptions
{
    /// <summary>The business timezone, used as the default for new Events.</summary>
    public const string DefaultTimezoneId = "America/Los_Angeles";

    private static readonly TimezoneOption[] s_common =
    [
        new("America/Los_Angeles", "Pacific (Los Angeles)"),
        new("America/Phoenix", "Arizona (Phoenix, no daylight saving)"),
        new("America/Denver", "Mountain (Denver)"),
        new("America/Chicago", "Central (Chicago)"),
        new("America/New_York", "Eastern (New York)"),
        new("America/Anchorage", "Alaska (Anchorage)"),
        new("Pacific/Honolulu", "Hawaii (Honolulu)"),
    ];

    /// <summary>Builds the dropdown groups.</summary>
    /// <param name="availableIds">The IANA zone ids the runtime supports; non-IANA ids such as <c>UTC</c> are kept as-is.</param>
    /// <param name="currentId">The value already on the form, which is always offered even if the runtime does not list it.</param>
    /// <returns>The common group first, then the remaining zones, with no id listed twice.</returns>
    public static IReadOnlyList<TimezoneOptionGroup> Build(IEnumerable<string> availableIds, string? currentId)
    {
        ArgumentNullException.ThrowIfNull(availableIds);

        HashSet<string> commonIds = new(s_common.Select(option => option.Id), StringComparer.Ordinal);
        SortedSet<string> others = new(StringComparer.Ordinal);
        foreach (string id in availableIds)
        {
            if (!string.IsNullOrWhiteSpace(id) && !commonIds.Contains(id))
            {
                others.Add(id);
            }
        }

        string? current = string.IsNullOrWhiteSpace(currentId) ? null : currentId.Trim();
        if (current is not null && !commonIds.Contains(current))
        {
            others.Add(current);
        }

        List<TimezoneOptionGroup> groups = [new("United States", s_common)];
        if (others.Count > 0)
        {
            groups.Add(new("All timezones", [.. others.Select(id => new TimezoneOption(id, id.Replace('_', ' ')))]));
        }

        return groups;
    }

    /// <summary>Lists the IANA zone ids the current runtime supports.</summary>
    /// <returns>The ids; empty when the runtime has no timezone data.</returns>
    public static IEnumerable<string> SystemZoneIds() =>
        TimeZoneInfo.GetSystemTimeZones().Select(zone => zone.Id);
}
