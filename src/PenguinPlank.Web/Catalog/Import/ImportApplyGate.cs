using PenguinPlank.Contracts.CatalogImport;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>Decides whether the apply action is enabled (requirements 17.10, 17.15).</summary>
public static class ImportApplyGate
{
    /// <summary>The reason shown while an apply is running.</summary>
    public const string ApplyingReason = "An apply is in progress.";

    /// <summary>The reason shown when no row is selected.</summary>
    public const string NothingSelectedReason = "Select at least one Create or Update row to apply.";

    /// <summary>Evaluates the apply action for the current preview.</summary>
    /// <param name="preview">The current preview, including its decisions and selected counts.</param>
    /// <param name="isApplying">Whether an apply request is in progress.</param>
    /// <returns>Whether apply is enabled and, if not, why.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="preview"/> is <see langword="null"/>.</exception>
    public static ImportApplyAvailability Evaluate(ImportPreviewResponse preview, bool isApplying)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (isApplying)
        {
            return new ImportApplyAvailability(false, ApplyingReason);
        }

        int unconfirmed = ImportTypeRules.UnconfirmedCount(preview.TypeTracking, preview.Decisions);
        if (unconfirmed > 0)
        {
            string noun = unconfirmed == 1 ? "type has" : "types have";
            return new ImportApplyAvailability(false, $"Confirm Serialized or Quantity for every Shopify type before applying. {unconfirmed} {noun} no choice yet.");
        }

        if (preview.SelectedCreateCount + preview.SelectedUpdateCount == 0)
        {
            return new ImportApplyAvailability(false, NothingSelectedReason);
        }

        return new ImportApplyAvailability(true, null);
    }
}
