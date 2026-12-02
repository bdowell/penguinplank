namespace PenguinPlank.Contracts.Production;

/// <summary>
/// The request body for completing a production batch. The <c>Idempotency-Key</c> header is required.
/// </summary>
public sealed record CompleteBatchContract
{
    /// <summary>The quality disposition of every line and sublot that carries quantity.</summary>
    public IReadOnlyList<LineDispositionContract?>? Lines { get; init; }
}

/// <summary>The quality disposition of one batch line or sublot. Accepted, rework and scrap must add up to its quantity.</summary>
public sealed record LineDispositionContract
{
    /// <summary>The line or sublot identifier.</summary>
    public Guid? LineId { get; init; }

    /// <summary>The accepted quantity. It becomes finished stock at the Workshop. Omitted counts as zero.</summary>
    public int? Accepted { get; init; }

    /// <summary>The quantity sent back for rework. It never becomes stock. Omitted counts as zero.</summary>
    public int? Rework { get; init; }

    /// <summary>The scrapped quantity. It never becomes stock. Omitted counts as zero.</summary>
    public int? Scrap { get; init; }

    /// <summary>The stage of the batch's workflow snapshot the rework quantity returns to. Required with rework.</summary>
    public Guid? ReworkStageId { get; init; }

    /// <summary>Why the units were scrapped. Required with scrap.</summary>
    public string? ScrapReason { get; init; }
}
