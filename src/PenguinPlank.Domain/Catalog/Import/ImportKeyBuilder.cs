using System.Text;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Builds the stable external keys used to match imported Shopify records to catalog mappings
/// (catalog-csv-import requirements 6.16, 11.6).
/// </summary>
/// <remarks>
/// <para>
/// A product key is <c>p:{handle}</c>. A variant key is <c>v:{handle}|{option1}|{option2}|{option3}</c>
/// and always carries three option parts (a missing option is an empty part), so a key stays
/// stable whether or not the variant has a Variant_Name. Every part is trimmed and lowercased,
/// and <c>\</c> and <c>|</c> are escaped inside each part, so two different option tuples can
/// never produce one key. The <c>p:</c> and <c>v:</c> prefixes keep product and variant keys in
/// separate spaces.
/// </para>
/// <para>
/// When a Shopify identifier column is present the keys are <c>p:id:{value}</c> and
/// <c>v:id:{value}</c>; derivation from handle and options is bypassed.
/// </para>
/// <para>All members are pure.</para>
/// </remarks>
public static class ImportKeyBuilder
{
    /// <summary>The maximum number of characters in an external key.</summary>
    public const int MaxLength = 200;

    private const string ProductPrefix = "p:";
    private const string VariantPrefix = "v:";
    private const string IdentifierMarker = "id:";
    private const char PartSeparator = '|';
    private const char EscapeCharacter = '\\';
    private const int VariantOptionCount = 3;

    /// <summary>Trims a value and lowercases it with the invariant culture.</summary>
    /// <param name="value">The value to normalize; <see langword="null"/> is treated as empty.</param>
    /// <returns>The normalized value.</returns>
    public static string Normalize(string? value)
    {
        return (value ?? string.Empty).Trim().ToLowerInvariant();
    }

    /// <summary>Builds the key of a product derived from its handle.</summary>
    /// <param name="handle">The Shopify handle.</param>
    /// <returns>The key <c>p:{handle}</c> with the handle normalized and escaped.</returns>
    public static string ProductKey(string? handle)
    {
        return ProductPrefix + EscapePart(Normalize(handle));
    }

    /// <summary>Builds the key of a variant derived from its handle and option values.</summary>
    /// <param name="handle">The Shopify handle.</param>
    /// <param name="optionValues">
    /// The option values in option order. Missing trailing values count as empty; values beyond
    /// the third are ignored.
    /// </param>
    /// <returns>The key <c>v:{handle}|{option1}|{option2}|{option3}</c>.</returns>
    public static string VariantKey(string? handle, IReadOnlyList<string?> optionValues)
    {
        ArgumentNullException.ThrowIfNull(optionValues);

        var builder = new StringBuilder(VariantPrefix);
        builder.Append(EscapePart(Normalize(handle)));

        for (int index = 0; index < VariantOptionCount; index++)
        {
            string? value = index < optionValues.Count ? optionValues[index] : null;
            builder.Append(PartSeparator);
            builder.Append(EscapePart(Normalize(value)));
        }

        return builder.ToString();
    }

    /// <summary>Builds the key of a product from a Shopify identifier column value.</summary>
    /// <param name="identifier">The identifier value.</param>
    /// <returns>The key <c>p:id:{value}</c>.</returns>
    public static string ProductIdentifierKey(string? identifier)
    {
        return ProductPrefix + IdentifierMarker + EscapePart(Normalize(identifier));
    }

    /// <summary>Builds the key of a variant from a Shopify identifier column value.</summary>
    /// <param name="identifier">The identifier value.</param>
    /// <returns>The key <c>v:id:{value}</c>.</returns>
    public static string VariantIdentifierKey(string? identifier)
    {
        return VariantPrefix + IdentifierMarker + EscapePart(Normalize(identifier));
    }

    /// <summary>Reports whether a key fits the maximum external key length.</summary>
    /// <param name="key">The key to check.</param>
    /// <returns><see langword="true"/> when the key has at most <see cref="MaxLength"/> characters.</returns>
    public static bool IsWithinMaxLength(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.Length <= MaxLength;
    }

    private static string EscapePart(string part)
    {
        if (part.IndexOf(EscapeCharacter, StringComparison.Ordinal) < 0
            && part.IndexOf(PartSeparator, StringComparison.Ordinal) < 0)
        {
            return part;
        }

        var builder = new StringBuilder(part.Length + 4);
        foreach (char character in part)
        {
            if (character == EscapeCharacter || character == PartSeparator)
            {
                builder.Append(EscapeCharacter);
            }

            builder.Append(character);
        }

        return builder.ToString();
    }
}
