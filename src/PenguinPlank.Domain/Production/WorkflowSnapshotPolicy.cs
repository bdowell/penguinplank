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
    /// Captures the snapshot for a new batch, leaving out the optional stages the Owner chose to skip for this
    /// job. The snapshot keeps the template order and the original <see cref="WorkflowStage.SequenceOrder"/>
    /// values, so a skipped stage simply has no entry and lines move from one included stage to the next.
    /// </summary>
    /// <param name="workflow">The template being started.</param>
    /// <param name="stages">The template's stages, including retired ones, in any order.</param>
    /// <param name="skippedStageIds">The stages to leave out; <see langword="null"/> or empty includes every stage.</param>
    /// <returns>
    /// The snapshot, or a <see cref="ErrorCode.Validation"/> failure when a skipped stage is not an active stage of
    /// the workflow, is required, or when skipping would leave the batch with no stages.
    /// </returns>
    public static Result<WorkflowSnapshot> CaptureForBatch(
        ProductionWorkflow workflow,
        IReadOnlyList<WorkflowStage> stages,
        IReadOnlyCollection<Guid>? skippedStageIds)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(stages);

        WorkflowSnapshot full = Capture(workflow, stages);
        if (skippedStageIds is null || skippedStageIds.Count == 0)
        {
            return full.Stages.Count == 0
                ? Result.Failure<WorkflowSnapshot>(ErrorCode.Validation, "The workflow has no stages, so a batch cannot start from it.")
                : Result.Success(full);
        }

        Dictionary<Guid, WorkflowStage> active = stages
            .Where(stage => !stage.IsRetired)
            .ToDictionary(stage => stage.Id);
        var skipped = new HashSet<Guid>();
        foreach (Guid stageId in skippedStageIds)
        {
            if (!active.TryGetValue(stageId, out WorkflowStage? stage))
            {
                return Result.Failure<WorkflowSnapshot>(
                    ErrorCode.Validation,
                    "A stage chosen to skip is not part of this workflow.");
            }

            if (!stage.IsOptional)
            {
                return Result.Failure<WorkflowSnapshot>(
                    ErrorCode.Validation,
                    $"The stage \"{stage.Name}\" is required, so it cannot be skipped.");
            }

            skipped.Add(stageId);
        }

        List<WorkflowSnapshotStage> included = [.. full.Stages.Where(stage => !skipped.Contains(stage.StageId))];
        if (included.Count == 0)
        {
            return Result.Failure<WorkflowSnapshot>(
                ErrorCode.Validation,
                "A batch needs at least one stage. Keep at least one stage ticked.");
        }

        return Result.Success(full with { Stages = included.AsReadOnly() });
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
