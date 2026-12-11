namespace PenguinPlank.Web.Operations;

/// <summary>Chooses the badge color family for a wood species name.</summary>
public static class WoodTint
{
    /// <summary>Returns the tint for a species name.</summary>
    /// <param name="speciesName">The species display name.</param>
    /// <returns>
    /// Cherry, Walnut or Maple when any whole word of the name equals that word, ignoring case;
    /// otherwise Neutral.
    /// </returns>
    public static WoodTintKey For(string speciesName)
    {
        if (string.IsNullOrWhiteSpace(speciesName))
        {
            return WoodTintKey.Neutral;
        }

        foreach (string word in SplitWords(speciesName))
        {
            if (word.Equals("cherry", StringComparison.OrdinalIgnoreCase))
            {
                return WoodTintKey.Cherry;
            }

            if (word.Equals("walnut", StringComparison.OrdinalIgnoreCase))
            {
                return WoodTintKey.Walnut;
            }

            if (word.Equals("maple", StringComparison.OrdinalIgnoreCase))
            {
                return WoodTintKey.Maple;
            }
        }

        return WoodTintKey.Neutral;
    }

    private static IEnumerable<string> SplitWords(string text)
    {
        int start = -1;
        for (int i = 0; i < text.Length; i++)
        {
            bool isWordChar = char.IsLetterOrDigit(text[i]);
            if (isWordChar && start < 0)
            {
                start = i;
            }
            else if (!isWordChar && start >= 0)
            {
                yield return text[start..i];
                start = -1;
            }
        }

        if (start >= 0)
        {
            yield return text[start..];
        }
    }
}
