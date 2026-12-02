namespace PenguinPlank.Application.Production;

/// <summary>A workflow template read model with its active stages in order.</summary>
public sealed record WorkflowView
{
    /// <summary>The template identifier.</summary>
    public required Guid WorkflowId { get; init; }

    /// <summary>The template name.</summary>
    public required string Name { get; init; }

    /// <summary>The optional description.</summary>
    public string? Description { get; init; }

    /// <summary>Whether the template is selectable for new batches.</summary>
    public required bool ActiveFlag { get; init; }

    /// <summary>The stages in order. Omitted (retired) stages are not included.</summary>
    public required IReadOnlyList<WorkflowStageView> Stages { get; init; }

    /// <summary>The opaque concurrency token an edit must present.</summary>
    public required string ETagToken { get; init; }
}

/// <summary>One stage of a <see cref="WorkflowView"/>.</summary>
public sealed record WorkflowStageView
{
    /// <summary>The stage identifier.</summary>
    public required Guid StageId { get; init; }

    /// <summary>The stage name.</summary>
    public required string Name { get; init; }

    /// <summary>The zero-based position within the template.</summary>
    public required int SequenceOrder { get; init; }

    /// <summary>The expected wait in whole hours, or <see langword="null"/> when the stage has no wait.</summary>
    public int? ExpectedWaitHours { get; init; }

    /// <summary>Gets a value indicating whether a batch may leave this stage out.</summary>
    public bool IsOptional { get; init; }
}
