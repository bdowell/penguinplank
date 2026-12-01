using PenguinPlank.Contracts.CatalogImport;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>
/// Pure rules for the Type tracking table. Nothing is ever preselected from the suggestion
/// (requirement 17.15).
/// </summary>
public static class ImportTypeRules
{
    /// <summary>Gets the tracking mode the Owner has confirmed for a type.</summary>
    /// <param name="row">The Type table row.</param>
    /// <param name="decisions">The current decisions, which take precedence over the row.</param>
    /// <returns>"Serialized" or "Quantity", or <see langword="null"/> when the Owner has not confirmed one.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static string? ConfirmedMode(TypeTrackingRowResponse row, ImportDecisionsContract decisions)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(decisions);
        string? fromDecisions = decisions.TypeTracking
            .FirstOrDefault(decision => string.Equals(decision.TypeKey, row.TypeKey, StringComparison.Ordinal))
            ?.TrackingMode;
        string? mode = fromDecisions ?? row.ConfirmedTrackingMode;
        return mode is not null && ImportVocabulary.TrackingModes.Contains(mode) ? mode : null;
    }

    /// <summary>Counts the types the Owner has not yet confirmed.</summary>
    /// <param name="rows">The Type table rows.</param>
    /// <param name="decisions">The current decisions.</param>
    /// <returns>The number of rows without a confirmed mode.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static int UnconfirmedCount(IReadOnlyList<TypeTrackingRowResponse> rows, ImportDecisionsContract decisions)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(decisions);
        return rows.Count(row => ConfirmedMode(row, decisions) is null);
    }
}
