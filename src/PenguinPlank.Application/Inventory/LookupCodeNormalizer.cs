namespace PenguinPlank.Application.Inventory;

/// <summary>
/// Pure normalization of an item Lookup_Query (requirements 11.2, 11.7).
/// </summary>
/// <remarks>
/// A keyboard-emulating scanner types the code followed by a carriage return and/or line feed. Those trailing
/// characters mark the query as complete and are not part of the code. Leading and trailing whitespace is
/// trimmed and the code is upper-cased with the invariant culture so matching ignores case.
/// </remarks>
public static class LookupCodeNormalizer
{
    /// <summary>The longest normalized code accepted. It is the longest of the SKU, barcode, and piece-code columns' practical sizes.</summary>
    public const int MaximumCodeLength = 100;

    /// <summary>Normalizes a raw query.</summary>
    /// <param name="rawCode">The text as submitted, possibly ending in CR and/or LF.</param>
    /// <returns>The normalized code, or <see langword="null"/> when nothing remains after trimming.</returns>
    public static string? Normalize(string? rawCode)
    {
        if (rawCode is null)
        {
            return null;
        }

        // Trim removes the scanner's trailing CR/LF as whitespace along with any other leading or trailing whitespace.
        string trimmed = rawCode.Trim();
        return trimmed.Length == 0 ? null : trimmed.ToUpperInvariant();
    }
}
