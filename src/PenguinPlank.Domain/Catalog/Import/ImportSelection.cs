namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Resolves which plan rows the Owner has selected for apply (catalog-csv-import requirements 8.2, 8.13).
/// </summary>
public static class ImportSelection
{
    /// <summary>
    /// Selects Create rows by default and Update rows only when overridden. Rows with any other outcome
    /// are never selectable, and overrides for unknown record numbers are ignored.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="decisions">The Owner's decisions, including selection overrides.</param>
    /// <returns>The selected record numbers.</returns>
    public static IReadOnlySet<int> Resolve(ImportPlan plan, ImportDecisions decisions)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(decisions);

        HashSet<int> selected = [];
        foreach (ImportPlanRow row in plan.Rows)
        {
            if (row.Outcome is not (ImportRowOutcome.Create or ImportRowOutcome.Update))
            {
                continue;
            }

            bool isSelected = decisions.SelectionOverrides.TryGetValue(row.RecordNumber, out bool overridden)
                ? overridden
                : row.Outcome == ImportRowOutcome.Create;
            if (isSelected)
            {
                selected.Add(row.RecordNumber);
            }
        }

        return selected;
    }
}
