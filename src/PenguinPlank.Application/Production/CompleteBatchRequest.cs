namespace PenguinPlank.Application.Production;

/// <summary>The inputs for completing a production batch (requirements 5.1 to 5.8).</summary>
public sealed record CompleteBatchRequest
{
    /// <summary>The batch to complete.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The quality disposition of every line and sublot that carries quantity.</summary>
    public IReadOnlyList<LineDispositionRequest?>? Lines { get; init; }
}

/// <summary>The quality disposition requested for one line or sublot.</summary>
public sealed record LineDispositionRequest
{
    /// <summary>The line or sublot being dispositioned.</summary>
    public Guid? LineId { get; init; }

    /// <summary>The accepted quantity. An omitted value counts as zero.</summary>
    public int? Accepted { get; init; }

    /// <summary>The quantity returned to a stage for rework. An omitted value counts as zero.</summary>
    public int? Rework { get; init; }

    /// <summary>The scrapped quantity. An omitted value counts as zero.</summary>
    public int? Scrap { get; init; }

    /// <summary>The stage of the workflow snapshot the rework quantity returns to. Required when rework is positive.</summary>
    public Guid? ReworkStageId { get; init; }

    /// <summary>The reason for the scrap. Required when scrap is positive.</summary>
    public string? ScrapReason { get; init; }
}

/// <summary>The recorded outcome of a batch completion.</summary>
/// <param name="BatchId">The batch identifier.</param>
/// <param name="Status">The batch status after completion.</param>
/// <param name="ETag">The strong ETag of the batch's row version.</param>
/// <param name="AcceptedQuantity">The total accepted quantity, which became finished stock.</param>
/// <param name="ReworkQuantity">The total rework quantity, which is outside every balance.</param>
/// <param name="ScrapQuantity">The total scrap quantity, which is outside every balance.</param>
/// <param name="Lines">The dispositioned lines and sublots.</param>
public sealed record BatchCompletionResult(
    Guid BatchId,
    string Status,
    string ETag,
    int AcceptedQuantity,
    int ReworkQuantity,
    int ScrapQuantity,
    IReadOnlyList<CompletedLineResult> Lines);

/// <summary>The recorded disposition of one line or sublot.</summary>
/// <param name="LineId">The line identifier.</param>
/// <param name="VariantId">The variant produced.</param>
/// <param name="Quantity">The quantity of the line.</param>
/// <param name="AcceptedQuantity">The accepted quantity.</param>
/// <param name="ReworkQuantity">The rework quantity.</param>
/// <param name="ScrapQuantity">The scrap quantity.</param>
/// <param name="CurrentStageId">The stage the line is at, which is the rework stage when units went back.</param>
/// <param name="ScrapReason">The scrap reason, if any units were scrapped.</param>
public sealed record CompletedLineResult(
    Guid LineId,
    Guid VariantId,
    int Quantity,
    int AcceptedQuantity,
    int ReworkQuantity,
    int ScrapQuantity,
    Guid? CurrentStageId,
    string? ScrapReason);
