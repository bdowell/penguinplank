namespace PenguinPlank.Web.Sales;

/// <summary>
/// Interprets text entered in the item lookup field, including input from a keyboard-emulating scanner that
/// ends with a carriage return or line feed (requirements 11.2 and 11.7).
/// </summary>
public static class LookupInput
{
    /// <summary>Determines whether the text ends a scan, so the query is complete without a button press.</summary>
    /// <param name="text">The raw field text.</param>
    /// <returns><see langword="true"/> when the text ends with a carriage return or a line feed.</returns>
    public static bool IsTerminated(string? text) =>
        !string.IsNullOrEmpty(text) && text[^1] is '\r' or '\n';

    /// <summary>Turns raw field text into a query.</summary>
    /// <param name="text">The raw field text, possibly padded or ending in CR/LF.</param>
    /// <returns>The trimmed query, or <see langword="null"/> when nothing remains.</returns>
    /// <remarks>
    /// A scanner can send the code followed by a terminator, and some inputs carry more than one line. Only the
    /// first non-blank line is used, so a repeated terminator never changes the code.
    /// </remarks>
    public static string? ToQuery(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string[] lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length == 0 ? null : lines[0];
    }
}
