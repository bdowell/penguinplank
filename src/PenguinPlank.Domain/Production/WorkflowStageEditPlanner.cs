using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>
/// Decides how an edited stage list maps onto a template's existing stages (requirement 3.2).
/// </summary>
/// <remarks>
/// Stage identity is preserved: a draft that names an existing stage keeps that row, so a started batch's
/// snapshot and its <c>StageHistory</c> keep pointing at a real stage. A draft without an identifier is a
/// new stage. An existing stage that no draft names is omitted, which retires it.
/// </remarks>
public static class WorkflowStageEditPlanner
{
    /// <summary>Plans the stage changes of an edit over already validated drafts.</summary>
    /// <param name="activeStageIds">The identifiers of the template's current, non-retired stages.</param>
    /// <param name="drafts">The validated drafts in their intended order.</param>
    /// <returns>The plan, or a <see cref="ErrorCode.Validation"/> failure when a draft names an unknown stage.</returns>
    public static Result<WorkflowStageEditPlan> Plan(
        IReadOnlyCollection<Guid> activeStageIds,
        IReadOnlyList<WorkflowStageDraft> drafts)
    {
        ArgumentNullException.ThrowIfNull(activeStageIds);
        ArgumentNullException.ThrowIfNull(drafts);

        var active = new HashSet<Guid>(activeStageIds);
        var kept = new HashSet<Guid>();
        var stages = new List<PlannedWorkflowStage>(drafts.Count);

        for (int index = 0; index < drafts.Count; index++)
        {
            WorkflowStageDraft draft = drafts[index];
            if (draft.StageId is Guid stageId)
            {
                if (!active.Contains(stageId))
                {
                    return Result.Failure<WorkflowStageEditPlan>(
                        ErrorCode.Validation,
                        $"Stage {index + 1} does not belong to this workflow.");
                }

                kept.Add(stageId);
            }

            stages.Add(new PlannedWorkflowStage(
                draft.StageId,
                // The drafts are already validated (see Plan's contract), so each name is present.
                draft.Name!.Trim(),
                index,
                draft.ExpectedWaitHours ?? 0,
                draft.IsOptional));
        }

        List<Guid> retired = activeStageIds.Where(stageId => !kept.Contains(stageId)).ToList();

        return Result.Success(new WorkflowStageEditPlan(stages.AsReadOnly(), retired.AsReadOnly()));
    }
}
