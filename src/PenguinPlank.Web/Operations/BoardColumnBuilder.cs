namespace PenguinPlank.Web.Operations;

/// <summary>One column of the Board view: the shown lines at one stage name.</summary>
/// <param name="StageName">The stage name shown as the column heading.</param>
/// <param name="Units">The units in the column.</param>
/// <param name="Rows">The rows, in the order they were given.</param>
public sealed record BoardColumn(string StageName, int Units, IReadOnlyList<QueueRow> Rows);

/// <summary>Groups queue rows into Board columns by stage name.</summary>
public static class BoardColumnBuilder
{
    /// <summary>The heading of the column holding lines that have not started.</summary>
    public const string NotStartedName = "Not started";

    /// <summary>
    /// Builds the columns. Rows are grouped by their current stage name, trimmed and ignoring case. Lines without a
    /// stage form a leading column. Other columns are ordered by the smallest position of their stage name in the
    /// stage lists of their rows' batches; a stage missing from those lists sorts after known stages.
    /// </summary>
    /// <param name="shown">The rows to show, in queue order.</param>
    /// <returns>The columns, none of them empty.</returns>
    public static IReadOnlyList<BoardColumn> Build(IReadOnlyList<QueueRow> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        List<QueueRow> notStarted = [.. shown.Where(row => row.Line.StageId is null)];
        List<BoardColumn> columns = [];
        if (notStarted.Count > 0)
        {
            columns.Add(new BoardColumn(NotStartedName, notStarted.Sum(row => row.Line.Quantity), notStarted));
        }

        IEnumerable<BoardColumn> stageColumns = shown
            .Where(row => row.Line.StageId is not null)
            .GroupBy(row => row.Line.StageName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => (Column: new BoardColumn(group.First().Line.StageName.Trim(), group.Sum(row => row.Line.Quantity), [.. group]), Index: SmallestIndex(group)))
            .OrderBy(entry => entry.Index)
            .ThenBy(entry => entry.Column.StageName, StringComparer.OrdinalIgnoreCase)
            .Select(entry => entry.Column);
        columns.AddRange(stageColumns);
        return columns;
    }

    private static int SmallestIndex(IEnumerable<QueueRow> rows)
    {
        int smallest = int.MaxValue;
        foreach (QueueRow row in rows)
        {
            string name = row.Line.StageName.Trim();
            for (int index = 0; index < row.Batch.Stages.Count && index < smallest; index++)
            {
                if (string.Equals(row.Batch.Stages[index].Name.Trim(), name, StringComparison.OrdinalIgnoreCase))
                {
                    smallest = index;
                }
            }
        }

        return smallest;
    }
}
