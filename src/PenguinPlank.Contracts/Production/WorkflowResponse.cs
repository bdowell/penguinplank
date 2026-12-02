namespace PenguinPlank.Contracts.Production;

/// <summary>The transport shape of a workflow template. <see cref="ETag"/> is the token an edit must send.</summary>
public sealed record WorkflowResponse
{
    /// <summary>The template identifier.</summary>
    public required Guid WorkflowId { get; init; }

    /// <summary>The template name.</summary>
    public required string Name { get; init; }

    /// <summary>The optional description.</summary>
    public string? Description { get; init; }

    /// <summary>Whether the template is selectable for new batches.</summary>
    public required bool ActiveFlag { get; init; }

    /// <summary>The stages in order.</summary>
    public required IReadOnlyList<WorkflowStageResponse> Stages { get; init; }

    /// <summary>The opaque concurrency token.</summary>
    public required string ETag { get; init; }
}
