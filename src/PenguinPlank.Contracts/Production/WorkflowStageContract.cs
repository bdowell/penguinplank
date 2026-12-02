namespace PenguinPlank.Contracts.Production;

/// <summary>
/// One stage in a workflow create or edit body. The position in the list is the stage's order.
/// </summary>
public sealed record WorkflowStageContract
{
    /// <summary>The existing stage this entry keeps. Omit it to add a new stage.</summary>
    public Guid? StageId { get; init; }

    /// <summary>The stage name.</summary>
    public string? Name { get; init; }

    /// <summary>The optional expected wait in whole hours. Omit it for no wait.</summary>
    public int? ExpectedWaitHours { get; init; }

    /// <summary>Whether a batch may leave this stage out. Omit it, or send false, for a required stage.</summary>
    public bool? IsOptional { get; init; }
}
