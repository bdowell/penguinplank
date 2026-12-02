namespace PenguinPlank.Domain.Markets;

/// <summary>
/// Converts a <see cref="PackingItemKind"/> to and from the label stored in <c>ReferenceType</c> on packing template
/// and event packing rows (requirement 6.10).
/// </summary>
/// <remarks>The label is the enum member name, never its number.</remarks>
public static class PackingItemKindNames
{
    /// <summary>Gets the label stored for a kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The member name, for example <c>Consumable</c>.</returns>
    public static string ToStored(PackingItemKind kind) => kind.ToString();

    /// <summary>Parses a kind name from a request or a stored label, ignoring case and surrounding whitespace.</summary>
    /// <param name="value">The kind name.</param>
    /// <param name="kind">The parsed kind when the name is defined.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> names a defined kind.</returns>
    public static bool TryParse(string? value, out PackingItemKind kind)
    {
        kind = PackingItemKind.Product;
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

        if (Enum.TryParse(name, ignoreCase: true, out PackingItemKind parsed) && Enum.IsDefined(parsed))
        {
            kind = parsed;
            return true;
        }

        return false;
    }
}
