namespace PenguinPlank.Contracts.Production;

/// <summary>
/// The request body for creating a workflow template. The required <c>Idempotency-Key</c> travels as an
/// HTTP header, not in the body.
/// </summary>
public sealed record CreateWorkflowContract
{
    /// <summary>The template name.</summary>
    public string? Name { get; init; }

    /// <summary>An optional description.</summary>
    public string? Description { get; init; }

    /// <summary>The stages in their intended order. At least one is required.</summary>
    public IReadOnlyList<WorkflowStageContract?>? Stages { get; init; }
}
