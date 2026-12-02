using System.Globalization;

namespace PenguinPlank.Web.Markets;

/// <summary>
/// Converts between a <c>datetime-local</c> input value and a local <see cref="DateTime"/>. Browsers send
/// the value as <c>yyyy-MM-ddTHH:mm</c>, or with seconds when the input allows them, always in an invariant
/// format regardless of the user's locale. Parsing is explicit so a picked value is never silently dropped.
/// </summary>
public static class LocalDateTimeText
{
    private static readonly string[] s_formats = ["yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.FFFFFFF"];

    /// <summary>Formats a value for a <c>datetime-local</c> input.</summary>
    /// <param name="value">The local date and time, or <see langword="null"/>.</param>
    /// <returns>The input value, or an empty string when there is no value.</returns>
    public static string Format(DateTime? value) =>
        value is { } local ? local.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>Parses a <c>datetime-local</c> input value.</summary>
    /// <param name="text">The raw input value.</param>
    /// <returns>The local date and time with an unspecified kind, or <see langword="null"/> when the text is blank or not a valid value.</returns>
    public static DateTime? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return DateTime.TryParseExact(text.Trim(), s_formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed)
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified)
            : null;
    }
}
