namespace PenguinPlank.Contracts.Production;

/// <summary>The transport shape of one line or sublot of a production batch.</summary>
public sealed record ProductionBatchLineResponse
{
    /// <summary>The line identifier.</summary>
    public Guid LineId { get; init; }

    /// <summary>The parent line when this is a sublot, otherwise <see langword="null"/>.</summary>
    public Guid? ParentLineId { get; init; }

    /// <summary>The variant produced.</summary>
    public Guid VariantId { get; init; }

    /// <summary>The planned whole quantity.</summary>
    public int PlannedQuantity { get; init; }

    /// <summary>The accepted quantity recorded at completion.</summary>
    public int AcceptedQuantity { get; init; }

    /// <summary>The rework quantity recorded at completion. It is outside every balance.</summary>
    public int ReworkQuantity { get; init; }

    /// <summary>The scrap quantity recorded at completion.</summary>
    public int ScrapQuantity { get; init; }

    /// <summary>The reason recorded for the scrap, or <see langword="null"/> when nothing was scrapped.</summary>
    public string? ScrapReason { get; init; }

    /// <summary>The user who recorded the scrap, or <see langword="null"/> when nothing was scrapped.</summary>
    public Guid? ScrapRecordedByUserId { get; init; }

    /// <summary>The instant the scrap was recorded, or <see langword="null"/> when nothing was scrapped.</summary>
    public DateTimeOffset? ScrapRecordedAtUtc { get; init; }

    /// <summary>The stage the line is at, if any.</summary>
    public Guid? CurrentStageId { get; init; }

    /// <summary>The instant before which the line must not leave a waiting stage, or <see langword="null"/>.</summary>
    public DateTimeOffset? WaitUntilUtc { get; init; }

    /// <summary>The line disposition label, such as <c>InProgress</c>, <c>Split</c>, or <c>Completed</c>.</summary>
    public string? Disposition { get; init; }

    /// <summary>The line's concurrency token, the value a stage change sends in <c>If-Match</c>.</summary>
    public string ETag { get; init; } = string.Empty;
}
