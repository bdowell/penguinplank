using System.Text.Json.Serialization;

namespace PenguinPlank.Contracts.Production;

/// <summary>The transport shape of one workflow stage.</summary>
public sealed record WorkflowStageResponse
{
    /// <summary>The stage identifier.</summary>
    public required Guid StageId { get; init; }

    /// <summary>The stage name.</summary>
    public required string Name { get; init; }

    /// <summary>The zero-based position within the template.</summary>
    public required int SequenceOrder { get; init; }

    /// <summary>The expected wait in whole hours. Omitted when the stage has no wait.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExpectedWaitHours { get; init; }

    /// <summary>Whether a batch may leave this stage out.</summary>
    public bool IsOptional { get; init; }
}
