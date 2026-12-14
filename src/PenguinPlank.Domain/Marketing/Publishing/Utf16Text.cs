namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Checks that text is well-formed UTF-16, so it encodes to UTF-8 without any replacement character.</summary>
internal static class Utf16Text
{
    /// <summary>Determines whether every surrogate in the text is part of a valid pair.</summary>
    /// <param name="value">The text.</param>
    /// <returns><see langword="true"/> when the text has no lone high or low surrogate.</returns>
    internal static bool IsWellFormed(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        for (int i = 0; i < value.Length; i++)
        {
            char current = value[i];
            if (char.IsHighSurrogate(current))
            {
                if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                {
                    return false;
                }

                i++;
            }
            else if (char.IsLowSurrogate(current))
            {
                return false;
            }
        }

        return true;
    }
}
