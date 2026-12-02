namespace PenguinPlank.Contracts.Production;

/// <summary>
/// The transport shape of one production batch with its lines and sublots, including the rework and scrap
/// quantities of a completed batch.
/// </summary>
public sealed record ProductionBatchDetailResponse : ProductionBatchResponse
{
    /// <summary>
    /// The stages this batch follows, in order. This is the workflow copy taken when the batch was created, without
    /// any optional stages skipped for this job, so later workflow edits do not change it.
    /// </summary>
    public IReadOnlyList<BatchStageResponse> Stages { get; init; } = [];

    /// <summary>Whether the Owner can still permanently delete the batch, because nothing has happened to it yet.</summary>
    public bool CanDelete { get; init; }

    /// <summary>Why the batch was canceled. Omitted when it was not canceled.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CancelReason { get; init; }

    /// <summary>When the batch was canceled. Omitted when it was not canceled.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? CanceledAtUtc { get; init; }

    /// <summary>Every line and sublot, oldest first. A sublot names its parent line.</summary>
    public IReadOnlyList<ProductionBatchLineResponse> Lines { get; init; } = [];
}
