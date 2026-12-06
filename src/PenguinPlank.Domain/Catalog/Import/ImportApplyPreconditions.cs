using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>
/// Checks the conditions that must hold before an import preview is applied
/// (catalog-csv-import requirements 7.10, 8.2, 8.3, 8.13).
/// </summary>
public static class ImportApplyPreconditions
{
    /// <summary>
    /// Rejects an apply when nothing is selected or when the expected counts differ from the resolved selection.
    /// Every created variant is quantity-tracked, so no per-type tracking choice is required.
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
}
