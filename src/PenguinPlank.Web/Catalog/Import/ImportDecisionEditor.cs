using PenguinPlank.Contracts.CatalogImport;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>
/// Pure edits of an <see cref="ImportDecisionsContract"/>. The server replaces all decisions on each
/// update, so the page sends the complete result of these edits.
/// </summary>
public static class ImportDecisionEditor
{
    /// <summary>Records whether a Create or Update row is selected.</summary>
    /// <param name="decisions">The current decisions.</param>
    /// <param name="row">The row.</param>
    /// <param name="isSelected">The Owner's choice.</param>
    /// <returns>
    /// The new decisions. An override is stored only when the choice differs from the default for the
    /// row's outcome; a row that cannot be selected leaves the decisions unchanged.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static ImportDecisionsContract WithSelection(ImportDecisionsContract decisions, ImportPreviewRowResponse row, bool isSelected)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentNullException.ThrowIfNull(row);
        if (!ImportRowRules.IsSelectable(row.Outcome))
        {
            return decisions;
        }

        var overrides = new Dictionary<int, bool>(decisions.SelectionOverrides);
        if (isSelected == ImportRowRules.IsSelectedByDefault(row.Outcome))
        {
            overrides.Remove(row.RecordNumber);
        }
        else
        {
            overrides[row.RecordNumber] = isSelected;
        }

        return decisions with { SelectionOverrides = overrides };
    }

    /// <summary>Records the confirmed tracking mode of one Shopify type.</summary>
    /// <param name="decisions">The current decisions.</param>
    /// <param name="typeKey">The normalized type key.</param>
    /// <param name="trackingMode">"Serialized" or "Quantity".</param>
    /// <returns>The new decisions, with any earlier choice for the type replaced.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static ImportDecisionsContract WithTypeTracking(ImportDecisionsContract decisions, string typeKey, string trackingMode)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentNullException.ThrowIfNull(typeKey);
        ArgumentNullException.ThrowIfNull(trackingMode);
        List<TypeTrackingDecision> types =
        [
            .. decisions.TypeTracking.Where(existing => !string.Equals(existing.TypeKey, typeKey, StringComparison.Ordinal)),
            new TypeTrackingDecision { TypeKey = typeKey, TrackingMode = trackingMode },
        ];
        return decisions with { TypeTracking = types };
    }

    /// <summary>Records an accepted or declined SKU suggestion.</summary>
    /// <param name="decisions">The current decisions.</param>
    /// <param name="recordNumber">The record number of the row.</param>
    /// <param name="isAccepted"><see langword="true"/> to accept; <see langword="false"/> to decline.</param>
    /// <returns>The new decisions; the record is in exactly one of the accepted and declined lists.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="decisions"/> is <see langword="null"/>.</exception>
    public static ImportDecisionsContract WithSuggestion(ImportDecisionsContract decisions, int recordNumber, bool isAccepted)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        List<int> accepted = [.. decisions.AcceptedSuggestionRecordNumbers.Where(number => number != recordNumber)];
        List<int> declined = [.. decisions.DeclinedSuggestionRecordNumbers.Where(number => number != recordNumber)];
        (isAccepted ? accepted : declined).Add(recordNumber);
        return decisions with
        {
            AcceptedSuggestionRecordNumbers = accepted,
            DeclinedSuggestionRecordNumbers = declined,
        };
    }
}
