namespace PenguinPlank.Web.Operations;

/// <summary>Why a selected line is not advanced by a bulk advance.</summary>
public enum SkipReason
{
    /// <summary>A wait period is still running.</summary>
    Waiting,

    /// <summary>The line needs intervention before it can move.</summary>
    Blocked,

    /// <summary>The line is at its batch's last stage and has no next stage.</summary>
    LastStage,
}

/// <summary>A selected line that a bulk advance leaves alone.</summary>
/// <param name="Row">The skipped row.</param>
/// <param name="Reason">Why it is skipped.</param>
public sealed record SkippedLine(QueueRow Row, SkipReason Reason);

/// <summary>The outcome of planning a bulk advance.</summary>
/// <param name="Advance">The rows to advance, in selection order.</param>
/// <param name="Skipped">The rows left alone, in selection order.</param>
/// <param name="SelectedUnits">The units across every selected row, advanced or skipped.</param>
public sealed record BulkAdvancePlan(IReadOnlyList<QueueRow> Advance, IReadOnlyList<SkippedLine> Skipped, int SelectedUnits);

/// <summary>Splits a selection of queue rows into the lines that can advance now and the lines that cannot.</summary>
public static class BulkAdvancePlanner
{
    /// <summary>Plans a bulk advance.</summary>
    /// <param name="selected">The selected rows.</param>
    /// <returns>The plan. Input order is preserved in both lists.</returns>
    public static BulkAdvancePlan Plan(IReadOnlyList<QueueRow> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        List<QueueRow> advance = [];
        List<SkippedLine> skipped = [];
        int units = 0;
        foreach (QueueRow row in selected)
        {
            units += row.Line.Quantity;
            if (row.Readiness == QueueReadiness.Ready && row.Line.NextStageId is not null)
            {
                advance.Add(row);
            }
            else
            {
                skipped.Add(new SkippedLine(row, ReasonFor(row.Readiness)));
            }
        }

        return new BulkAdvancePlan(advance, skipped, units);
    }

    // A Ready row that reaches here has no next stage, so it is treated as being at the last stage.
    private static SkipReason ReasonFor(QueueReadiness readiness) => readiness switch
    {
        QueueReadiness.Waiting => SkipReason.Waiting,
        QueueReadiness.Blocked => SkipReason.Blocked,
        _ => SkipReason.LastStage,
    };
}
