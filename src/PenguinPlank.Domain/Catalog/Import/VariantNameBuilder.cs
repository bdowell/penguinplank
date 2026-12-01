namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Derives a Variant_Name from Shopify option values (catalog-csv-import requirement 4.13).
/// </summary>
public static class VariantNameBuilder
{
    /// <summary>The maximum number of characters in a Variant_Name.</summary>
    public const int MaxLength = 200;

    private const string DefaultTitle = "Default Title";
    private const string Separator = " / ";

    /// <summary>Joins the non-empty option values with <c> / </c> in option order.</summary>
    /// <param name="optionValues">The option values in option order; entries may be null or blank.</param>
    /// <returns>
    /// The joined name, or <see langword="null"/> when no option value is present or the only
    /// value is <c>Default Title</c> (ignoring case). The result is not length-checked; callers
    /// reject names over <see cref="MaxLength"/>.
    /// </returns>
    public static string? Build(IReadOnlyList<string?> optionValues)
    {
        ArgumentNullException.ThrowIfNull(optionValues);

        var parts = new List<string>(optionValues.Count);
        foreach (string? value in optionValues)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                parts.Add(value.Trim());
            }
        }

        if (parts.Count == 0)
        {
            return null;
        }

        if (parts.Count == 1 && string.Equals(parts[0], DefaultTitle, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return string.Join(Separator, parts);
    }
}
