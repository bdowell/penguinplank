using System.Text.Json.Serialization;

namespace PenguinPlank.Contracts.Production;

/// <summary>The transport shape of one stage in a batch's own workflow copy.</summary>
public sealed record BatchStageResponse
{
    /// <summary>The stage identifier.</summary>
    public required Guid StageId { get; init; }

    /// <summary>The stage name when the batch was created.</summary>
    public required string Name { get; init; }

    /// <summary>The stage position in the workflow. Skipped stages leave gaps.</summary>
    public required int SequenceOrder { get; init; }

    /// <summary>The expected wait in whole hours. Omitted when the stage has no wait.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExpectedWaitHours { get; init; }
}
