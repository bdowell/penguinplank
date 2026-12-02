namespace PenguinPlank.Application.Production;

/// <summary>Resolves the caller's sort field name to a <see cref="ProductionBatchSortField"/>.</summary>
/// <remarks>Pure and free of I/O. Every list sort ends with the batch identifier, so pages never overlap.</remarks>
public static class ProductionBatchSorting
{
    /// <summary>The field used when the caller names none.</summary>
    public const ProductionBatchSortField DefaultField = ProductionBatchSortField.TargetDate;

    /// <summary>Parses a sort field name, ignoring case and surrounding whitespace.</summary>
    /// <param name="value">The requested field name, or <see langword="null"/> or blank for the default.</param>
    /// <param name="field">The resolved field. It is <see cref="DefaultField"/> when the name is blank or unknown.</param>
    /// <returns><see langword="true"/> when the name is blank or names a defined field.</returns>
    public static bool TryParse(string? value, out ProductionBatchSortField field)
    {
        field = DefaultField;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        // A bare number would parse as an enum value, so only names are accepted.
        string name = value.Trim();
        if (!char.IsAsciiDigit(name[0])
            && Enum.TryParse(name, ignoreCase: true, out ProductionBatchSortField parsed)
            && Enum.IsDefined(parsed))
        {
            field = parsed;
            return true;
        }

        return false;
    }
}
