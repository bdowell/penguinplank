namespace PenguinPlank.Domain.Production;

/// <summary>
/// An immutable copy of a workflow template's ordered stages, taken when a production batch starts
/// (requirements 3.4, 3.5).
/// </summary>
/// <param name="WorkflowId">The identifier of the template the snapshot was captured from.</param>
/// <param name="WorkflowName">The template name at capture time.</param>
/// <param name="Stages">The stages in progression order at capture time.</param>
public sealed record WorkflowSnapshot(
    Guid WorkflowId,
    string WorkflowName,
    IReadOnlyList<WorkflowSnapshotStage> Stages);

/// <summary>One stage within a <see cref="WorkflowSnapshot"/>.</summary>
/// <param name="StageId">The identifier of the template stage.</param>
/// <param name="Name">The stage name at capture time.</param>
/// <param name="SequenceOrder">The stage position at capture time.</param>
/// <param name="ExpectedWaitHours">The expected wait in whole hours at capture time.</param>
public sealed record WorkflowSnapshotStage(
    Guid StageId,
    string Name,
    int SequenceOrder,
    int ExpectedWaitHours);
