namespace PenguinPlank.Web.Operations;

/// <summary>One product of one batch at a stage, as a compact chip in the summary.</summary>
/// <param name="BatchId">The batch.</param>
/// <param name="LineId">The first line of the chip, whose card the chip links to.</param>
/// <param name="Label">The product label.</param>
/// <param name="Quantity">The units at the stage.</param>
/// <param name="IsOverdue">Whether the batch is past its target date.</param>
/// <param name="IsDueBeforeNextEvent">Whether the batch is due before the next market.</param>
/// <param name="IsRework">Whether the units are rework.</param>
/// <param name="IsWaiting">Whether a wait period (for example glue curing) is still running.</param>
/// <param name="OrderLabel">The order the batch is for, or <see langword="null"/> for stock work.</param>
public sealed record SwimLaneItem(
    Guid BatchId,
    Guid LineId,
    string Label,
    int Quantity,
    bool IsOverdue,
    bool IsDueBeforeNextEvent,
    bool IsRework,
    bool IsWaiting,
    string? OrderLabel);

/// <summary>A stage column of a swim lane.</summary>
/// <param name="StageId">The stage, or <see langword="null"/> for work not started.</param>
/// <param name="Name">The stage name.</param>
/// <param name="Units">The units at the stage.</param>
/// <param name="Items">The chips at the stage, most urgent first.</param>
public sealed record SwimLaneStage(Guid? StageId, string Name, int Units, IReadOnlyList<SwimLaneItem> Items);

/// <summary>One workflow's work in production, laid out across its stages.</summary>
/// <param name="WorkflowId">The workflow.</param>
/// <param name="Name">The workflow name.</param>
/// <param name="Units">The units in production in this workflow.</param>
/// <param name="Stages">The stages in sequence order.</param>
public sealed record SwimLane(Guid WorkflowId, string Name, int Units, IReadOnlyList<SwimLaneStage> Stages);

/// <summary>Summarizes the workshop board as one swim lane per workflow, with a compact chip per product and batch at each stage.</summary>
public static class WorkshopSwimLanes
{
    /// <summary>Builds the swim lanes.</summary>
    /// <param name="view">The workshop board.</param>
    /// <param name="now">The current instant, used to tell whether a wait period is still running.</param>
    /// <returns>The lanes of workflows with work in production, in board order.</returns>
    public static IReadOnlyList<SwimLane> Build(WorkshopBoardView view, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(view);
        Dictionary<Guid, string?> orders = view.Batches
            .GroupBy(batch => batch.BatchId)
            .ToDictionary(group => group.Key, group => group.First().SourceOrderLabel);
        List<SwimLane> lanes = [];
        foreach (BoardWorkflow workflow in view.Workflows)
        {
            SwimLaneStage[] stages = [.. workflow.Stages.Select(stage => BuildStage(stage, orders, now))];
            int units = stages.Sum(stage => stage.Units);
            if (units > 0)
            {
                lanes.Add(new SwimLane(workflow.WorkflowId, workflow.Name, units, stages));
            }
        }

        return lanes;
    }

    // Lines of the same product, batch and kind (rework or not) at a stage, for example sublots, become one chip.
    private static SwimLaneStage BuildStage(BoardStage stage, IReadOnlyDictionary<Guid, string?> orders, DateTimeOffset now)
    {
        SwimLaneItem[] items =
        [
            .. stage.Lines
                .GroupBy(line => (line.BatchId, line.VariantLabel, line.IsRework))
                .Select(group =>
                {
                    BoardLine first = group.First();
                    return (Item: new SwimLaneItem(
                        first.BatchId,
                        first.LineId,
                        first.VariantLabel,
                        group.Sum(line => line.Quantity),
                        first.IsOverdue,
                        first.IsDueBeforeNextEvent,
                        first.IsRework,
                        group.Any(line => line.WaitUntilUtc > now),
                        orders.GetValueOrDefault(first.BatchId)), first.TargetDate, first.Priority);
                })
                .OrderByDescending(entry => entry.Item.IsOverdue)
                .ThenBy(entry => entry.TargetDate ?? DateOnly.MaxValue)
                .ThenByDescending(entry => entry.Priority)
                .ThenBy(entry => entry.Item.Label, StringComparer.CurrentCultureIgnoreCase)
                .Select(entry => entry.Item),
        ];
        return new SwimLaneStage(stage.StageId, stage.Name, items.Sum(item => item.Quantity), items);
    }
}
