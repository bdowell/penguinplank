using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>
/// Captures an immutable workflow snapshot and checks stage references against it
/// (requirements 3.4, 4.2).
/// </summary>
public static class WorkflowSnapshotPolicy
{
    /// <summary>
    /// Copies the workflow and its stages into a <see cref="WorkflowSnapshot"/>, ordered by
    /// <see cref="WorkflowStage.SequenceOrder"/>, leaving out retired stages. Later edits to the entities do not affect the result.
    /// </summary>
    /// <param name="workflow">The template being started.</param>
    /// <param name="orderedStages">The template's stages.</param>
    /// <returns>The snapshot.</returns>
    public static WorkflowSnapshot Capture(ProductionWorkflow workflow, IReadOnlyList<WorkflowStage> orderedStages)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(orderedStages);

        List<WorkflowSnapshotStage> stages = orderedStages
            .Where(stage => !stage.IsRetired)
            .OrderBy(stage => stage.SequenceOrder)
            .Select(stage => new WorkflowSnapshotStage(
                stage.Id,
                stage.Name,
                stage.SequenceOrder,
                stage.ExpectedWaitHours))
            .ToList();

        return new WorkflowSnapshot(workflow.Id, workflow.Name, stages.AsReadOnly());
    }

    /// <summary>
    /// Verifies that a requested stage is defined in the snapshot.
    /// </summary>
    /// <param name="snapshot">The batch's snapshot.</param>
    /// <param name="requestedStageId">The stage a transition names.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure when the stage is not in the snapshot.</returns>
    public static Result ValidateStageInSnapshot(WorkflowSnapshot snapshot, Guid requestedStageId)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return snapshot.Stages.Any(stage => stage.StageId == requestedStageId)
            ? Result.Success()
            : Result.Failure(ErrorCode.Validation, "The requested stage is not part of this batch's workflow.");
    }
}
