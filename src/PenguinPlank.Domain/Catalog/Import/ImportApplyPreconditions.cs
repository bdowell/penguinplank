using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Checks the conditions that must hold before an import preview is applied
/// (catalog-csv-import requirements 7.10, 8.2, 8.3, 8.13).
/// </summary>
public static class ImportApplyPreconditions
{
    /// <summary>
    /// Rejects an apply when nothing is selected, when a selected Create row's Shopify type has no confirmed
    /// tracking mode (naming each such type), or when the expected counts differ from the resolved selection.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="decisions">The Owner's decisions.</param>
    /// <param name="expected">The counts the Owner confirmed.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result Check(ImportPlan plan, ImportDecisions decisions, ApplyExpectation expected)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentNullException.ThrowIfNull(expected);

        IReadOnlySet<int> selected = ImportSelection.Resolve(plan, decisions);
        if (selected.Count == 0)
        {
            return Result.Failure(ErrorCode.Validation, "Select at least one row to import.");
        }

        List<ImportPlanRow> selectedRows = plan.Rows.Where(row => selected.Contains(row.RecordNumber)).ToList();
        List<ImportPlanRow> selectedCreates = selectedRows.Where(row => row.Outcome == ImportRowOutcome.Create).ToList();

        List<string> unconfirmed = selectedCreates
            .Select(row => TypeTrackingSuggestion.TypeKey(row.ShopifyType))
            .Distinct(StringComparer.Ordinal)
            .Where(key => !decisions.TypeTracking.ContainsKey(key))
            .Select(key => DisplayName(plan, key))
            .Order(StringComparer.Ordinal)
            .ToList();
        if (unconfirmed.Count > 0)
        {
            return Result.Failure(
                ErrorCode.Validation,
                "Confirm a tracking mode for each Shopify type before importing: " + string.Join(", ", unconfirmed) + ".");
        }

        int createCount = selectedCreates.Count;
        int updateCount = selectedRows.Count(row => row.Outcome == ImportRowOutcome.Update);
        if (createCount != expected.ExpectedCreateRows || updateCount != expected.ExpectedUpdateRows)
        {
            return Result.Failure(
                ErrorCode.Validation,
                $"The selection changed: expected {expected.ExpectedCreateRows} create and {expected.ExpectedUpdateRows} update rows, "
                + $"but {createCount} create and {updateCount} update rows are selected.");
        }

        return Result.Success();
    }

    private static string DisplayName(ImportPlan plan, string typeKey)
    {
        TypeTrackingRow? row = plan.TypeTable.FirstOrDefault(entry => string.Equals(entry.TypeKey, typeKey, StringComparison.Ordinal));
        return row?.DisplayType ?? typeKey;
    }
}
