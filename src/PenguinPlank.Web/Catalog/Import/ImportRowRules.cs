using PenguinPlank.Contracts.CatalogImport;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>Pure rules about which import rows the Owner can select (requirement 17.7).</summary>
public static class ImportRowRules
{
    /// <summary>Checks whether the Owner can select or deselect a row with this outcome.</summary>
    /// <param name="outcome">The row outcome.</param>
    /// <returns><see langword="true"/> for Create and Update rows.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="outcome"/> is <see langword="null"/>.</exception>
    public static bool IsSelectable(string outcome) => IsCreate(outcome) || IsUpdate(outcome);

    /// <summary>Checks whether a row with this outcome starts selected: Create rows do, Update rows do not.</summary>
    /// <param name="outcome">The row outcome.</param>
    /// <returns><see langword="true"/> for Create rows only.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="outcome"/> is <see langword="null"/>.</exception>
    public static bool IsSelectedByDefault(string outcome) => IsCreate(outcome);

    /// <summary>Checks whether the outcome is Create.</summary>
    /// <param name="outcome">The row outcome.</param>
    /// <returns><see langword="true"/> for Create.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="outcome"/> is <see langword="null"/>.</exception>
    public static bool IsCreate(string outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return string.Equals(outcome, ImportVocabulary.OutcomeCreate, StringComparison.Ordinal);
    }

    /// <summary>Checks whether the outcome is Update.</summary>
    /// <param name="outcome">The row outcome.</param>
    /// <returns><see langword="true"/> for Update.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="outcome"/> is <see langword="null"/>.</exception>
    public static bool IsUpdate(string outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return string.Equals(outcome, ImportVocabulary.OutcomeUpdate, StringComparison.Ordinal);
    }

    /// <summary>Builds the accessible name of a row's selection checkbox.</summary>
    /// <param name="row">The row.</param>
    /// <returns>For example "Select Create row 3, SKU ABC-1, for import".</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="row"/> is <see langword="null"/>.</exception>
    public static string SelectionLabel(ImportPreviewRowResponse row)
    {
        ArgumentNullException.ThrowIfNull(row);
        string sku = string.IsNullOrWhiteSpace(row.Sku) ? string.Empty : $", SKU {row.Sku}";
        return $"Select {row.Outcome} row {row.RecordNumber}{sku}, for import";
    }
}
