namespace PenguinPlank.Domain.Production;

/// <summary>
/// The decided stage changes for a workflow edit: the stages to keep in order, and the existing stages
/// the Owner omitted.
/// </summary>
/// <param name="Stages">The surviving stages in their new order.</param>
/// <param name="RetiredStageIds">The existing stages the edit omits. They are retired, not deleted.</param>
public sealed record WorkflowStageEditPlan(
    IReadOnlyList<PlannedWorkflowStage> Stages,
    IReadOnlyList<Guid> RetiredStageIds);

/// <summary>One stage of an edit plan with its trimmed name and zero-based order.</summary>
/// <param name="ExistingStageId">The stage being kept, or <see langword="null"/> when the stage is new.</param>
/// <param name="Name">The trimmed stage name.</param>
/// <param name="SequenceOrder">The zero-based position within the template.</param>
/// <param name="ExpectedWaitHours">The expected wait in whole hours; zero means no wait.</param>
/// <param name="IsOptional">Whether a batch may leave this stage out.</param>
public sealed record PlannedWorkflowStage(
    Guid? ExistingStageId,
    string Name,
    int SequenceOrder,
    int ExpectedWaitHours,
    bool IsOptional = false);
