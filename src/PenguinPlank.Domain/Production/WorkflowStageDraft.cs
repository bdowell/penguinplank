namespace PenguinPlank.Domain.Production;

/// <summary>
/// One stage as an Owner submitted it when creating or editing a workflow template. The position of the
/// draft in its list is the stage's order.
/// </summary>
/// <param name="StageId">The existing stage this draft keeps, or <see langword="null"/> for a new stage.</param>
/// <param name="Name">The stage name.</param>
/// <param name="ExpectedWaitHours">The optional expected wait in whole hours; <see langword="null"/> means no wait.</param>
/// <param name="IsOptional">Whether a batch may leave this stage out; stages are required unless marked optional.</param>
public sealed record WorkflowStageDraft(Guid? StageId, string? Name, int? ExpectedWaitHours, bool IsOptional = false);
