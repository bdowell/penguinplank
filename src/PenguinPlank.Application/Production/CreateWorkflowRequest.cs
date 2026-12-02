using PenguinPlank.Domain.Production;

namespace PenguinPlank.Application.Production;

/// <summary>The inputs for creating a workflow template (requirements 3.1, 3.2).</summary>
public sealed record CreateWorkflowRequest
{
    /// <summary>The template name.</summary>
    public string? Name { get; init; }

    /// <summary>An optional description of what the template is for.</summary>
    public string? Description { get; init; }

    /// <summary>The stages in their intended order.</summary>
    public IReadOnlyList<WorkflowStageDraft?>? Stages { get; init; }
}
