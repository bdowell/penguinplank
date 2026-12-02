namespace PenguinPlank.Contracts.Production;

/// <summary>
/// The transport shape of one production batch with its lines and sublots, including the rework and scrap
/// quantities of a completed batch.
/// </summary>
public sealed record ProductionBatchDetailResponse : ProductionBatchResponse
{
    /// <summary>Every line and sublot, oldest first. A sublot names its parent line.</summary>
    public IReadOnlyList<ProductionBatchLineResponse> Lines { get; init; } = [];
}
