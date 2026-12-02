namespace PenguinPlank.Contracts.Production;

/// <summary>
/// The request body for moving a batch line or sublot to another stage. The current row version travels as the
/// <c>If-Match</c> header.
/// </summary>
public sealed record StageTransitionContract
{
    /// <summary>The stage to enter. It must be part of the batch's workflow.</summary>
    public Guid? TargetStageId { get; init; }

    /// <summary>An optional note recorded with the transition.</summary>
    public string? Note { get; init; }

    /// <summary>
    /// An Owner's reason for overriding an active wait. Leave it out unless the wait must be overridden.
    /// </summary>
    public string? WaitOverrideReason { get; init; }
}
