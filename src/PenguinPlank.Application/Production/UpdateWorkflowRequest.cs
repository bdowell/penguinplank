using PenguinPlank.Domain.Production;

namespace PenguinPlank.Application.Production;

/// <summary>
/// The inputs for editing a workflow template. The submitted stage list replaces the template's stages:
/// a draft with a stage identifier keeps that stage, a draft without one adds a stage, and an existing
/// stage no draft names is omitted (requirement 3.2).
/// </summary>
public sealed record UpdateWorkflowRequest
{
    /// <summary>The template being edited.</summary>
    public required Guid WorkflowId { get; init; }

    /// <summary>The opaque row-version token the edit must match (the <c>If-Match</c> value).</summary>
    public string? ExpectedVersion { get; init; }

    /// <summary>The template name.</summary>
    public string? Name { get; init; }

    /// <summary>An optional description.</summary>
    public string? Description { get; init; }

    /// <summary>Whether the template stays selectable for new batches.</summary>
    public bool ActiveFlag { get; init; } = true;

    /// <summary>The stages in their intended order.</summary>
    public IReadOnlyList<WorkflowStageDraft?>? Stages { get; init; }
}
