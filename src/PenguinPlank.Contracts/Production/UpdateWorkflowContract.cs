namespace PenguinPlank.Contracts.Production;

/// <summary>
/// The request body for editing a workflow template. The current row version travels as the <c>If-Match</c>
/// header. The stage list replaces the template's stages: entries with a stage identifier are kept and
/// reordered, entries without one are added, and existing stages left out are omitted.
/// </summary>
public sealed record UpdateWorkflowContract
{
    /// <summary>The template name.</summary>
    public string? Name { get; init; }

    /// <summary>An optional description.</summary>
    public string? Description { get; init; }

    /// <summary>Whether the template stays selectable for new batches. Defaults to <see langword="true"/>.</summary>
    public bool ActiveFlag { get; init; } = true;

    /// <summary>The stages in their intended order. At least one is required.</summary>
    public IReadOnlyList<WorkflowStageContract?>? Stages { get; init; }
}
