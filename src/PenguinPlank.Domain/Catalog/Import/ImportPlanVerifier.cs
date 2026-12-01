namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Detects selected rows whose recomputed plan differs from the plan the Owner previewed
/// (catalog-csv-import requirements 8.5, 8.15).
/// </summary>
public static class ImportPlanVerifier
{
    /// <summary>
    /// Finds selected rows whose outcome, field differences, or messages differ between the plans, matched by
    /// record number. A selected row missing from the recomputed plan is stale. Record numbers that are not
    /// in the previewed plan are ignored.
    /// </summary>
    /// <param name="previewed">The plan the Owner saw.</param>
    /// <param name="recomputed">The plan recomputed at apply time.</param>
    /// <param name="selectedRecordNumbers">The selected record numbers.</param>
    /// <returns>The stale rows ordered by record number.</returns>
    public static IReadOnlyList<StaleRow> FindStaleRows(
        ImportPlan previewed,
        ImportPlan recomputed,
        IReadOnlySet<int> selectedRecordNumbers)
    {
        ArgumentNullException.ThrowIfNull(previewed);
        ArgumentNullException.ThrowIfNull(recomputed);
        ArgumentNullException.ThrowIfNull(selectedRecordNumbers);

        Dictionary<int, ImportPlanRow> recomputedByNumber = recomputed.Rows
            .GroupBy(row => row.RecordNumber)
            .ToDictionary(group => group.Key, group => group.First());

        List<StaleRow> stale = [];
        foreach (ImportPlanRow before in previewed.Rows.OrderBy(row => row.RecordNumber))
        {
            if (!selectedRecordNumbers.Contains(before.RecordNumber))
            {
                continue;
            }

            if (!recomputedByNumber.TryGetValue(before.RecordNumber, out ImportPlanRow? after))
            {
                stale.Add(new StaleRow(before.RecordNumber, before.LineNumber, before.Handle, before.Sku, before.Outcome, null));
            }
            else if (HasChanged(before, after))
            {
                stale.Add(new StaleRow(after.RecordNumber, after.LineNumber, after.Handle, after.Sku, before.Outcome, after.Outcome));
            }
        }

        return stale;
    }

    private static bool HasChanged(ImportPlanRow before, ImportPlanRow after)
    {
        return before.Outcome != after.Outcome
            || !before.ProductDiffs.SequenceEqual(after.ProductDiffs)
            || !before.VariantDiffs.SequenceEqual(after.VariantDiffs)
            || !before.Messages.SequenceEqual(after.Messages);
    }
}
