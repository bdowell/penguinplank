namespace PenguinPlank.Domain.Dashboard;

/// <summary>A stage of a production workflow, as needed to name a line's next action.</summary>
/// <param name="StageId">The stage id.</param>
/// <param name="Name">The stage name.</param>
/// <param name="SequenceOrder">The stage's order in the workflow. A negative value marks a retired stage.</param>
public sealed record WorkflowStageReference(Guid StageId, string Name, int SequenceOrder);

/// <summary>An open production line sitting at a stage, considered for the dashboard's blocked-stage panel.</summary>
/// <param name="LineId">The line id.</param>
/// <param name="BatchId">The owning batch id.</param>
/// <param name="CurrentStageId">The stage the line sits at.</param>
/// <param name="RemainingQuantity">The whole quantity still to be produced on the line.</param>
/// <param name="WaitUntilUtc">The instant before which the line may not leave its stage, or null when no wait applies.</param>
/// <param name="WorkflowStages">The stages of the line's workflow.</param>
public sealed record OpenLineStageInput(
    Guid LineId,
    Guid BatchId,
    Guid CurrentStageId,
    int RemainingQuantity,
    DateTimeOffset? WaitUntilUtc,
    IReadOnlyList<WorkflowStageReference> WorkflowStages);

/// <summary>A line that cannot leave its stage yet, with what to do once it can.</summary>
/// <param name="LineId">The line id.</param>
/// <param name="BatchId">The owning batch id.</param>
/// <param name="StageId">The blocking stage id.</param>
/// <param name="StageName">The blocking stage name, or null when the stage is not in the workflow.</param>
/// <param name="RemainingQuantity">The whole quantity still to be produced on the line.</param>
/// <param name="WaitUntilUtc">The instant the wait ends.</param>
/// <param name="NextStageName">The name of the stage the line advances to, or null when it is at the last stage.</param>
public sealed record BlockedStage(
    Guid LineId,
    Guid BatchId,
    Guid StageId,
    string? StageName,
    int RemainingQuantity,
    DateTimeOffset WaitUntilUtc,
    string? NextStageName);

/// <summary>Selects the lines blocked by an active wait period and names their next action (requirement 13.3).</summary>
public static class BlockedStagePolicy
{
    /// <summary>
    /// Returns the lines whose wait period has not ended at <paramref name="nowUtc"/>, ordered by the end of the wait
    /// and then by line id. A line with no wait, or whose wait has ended, is not blocked.
    /// </summary>
    /// <param name="lines">The open lines to consider.</param>
    /// <param name="nowUtc">The current instant, from an injected <see cref="TimeProvider"/>.</param>
    /// <returns>The blocked lines.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="lines"/> is null.</exception>
    public static IReadOnlyList<BlockedStage> Find(IEnumerable<OpenLineStageInput> lines, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(lines);

        return lines
            .Where(line => line.WaitUntilUtc is { } waitUntil && waitUntil > nowUtc)
            .OrderBy(line => line.WaitUntilUtc)
            .ThenBy(line => line.LineId)
            .Select(line =>
            {
                WorkflowStageReference? current = line.WorkflowStages.FirstOrDefault(stage => stage.StageId == line.CurrentStageId);
                return new BlockedStage(
                    line.LineId,
                    line.BatchId,
                    line.CurrentStageId,
                    current?.Name,
                    line.RemainingQuantity,
                    // Only lines with an active wait were kept by the Where above.
                    line.WaitUntilUtc!.Value,
                    FindNextStage(line.WorkflowStages, current)?.Name);
            })
            .ToList();
    }

    /// <summary>
    /// Finds the active stage that follows <paramref name="current"/>: the lowest-ordered non-retired stage with a
    /// higher sequence order.
    /// </summary>
    /// <param name="stages">The stages of the workflow.</param>
    /// <param name="current">The stage the line sits at, or null when it is unknown.</param>
    /// <returns>The next stage, or null when there is none.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stages"/> is null.</exception>
    public static WorkflowStageReference? FindNextStage(
        IEnumerable<WorkflowStageReference> stages,
        WorkflowStageReference? current)
    {
        ArgumentNullException.ThrowIfNull(stages);

        if (current is null)
        {
            return null;
        }

        return stages
            .Where(stage => stage.SequenceOrder >= 0 && stage.SequenceOrder > current.SequenceOrder)
            .OrderBy(stage => stage.SequenceOrder)
            .ThenBy(stage => stage.StageId)
            .FirstOrDefault();
    }
}
