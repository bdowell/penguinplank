namespace PenguinPlank.Contracts.Production;

/// <summary>The recorded outcome of a batch completion, including the rework and scrap quantities.</summary>
public sealed record CompleteBatchResponse
{
    /// <summary>The batch identifier.</summary>
    public Guid BatchId { get; init; }

    /// <summary>The batch status.</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>The batch's row version.</summary>
    public string ETag { get; init; } = string.Empty;

    /// <summary>The total accepted quantity, which became finished stock.</summary>
    public int AcceptedQuantity { get; init; }

    /// <summary>The total rework quantity, which is outside every balance.</summary>
    public int ReworkQuantity { get; init; }

    /// <summary>The total scrap quantity, which is outside every balance.</summary>
    public int ScrapQuantity { get; init; }

    /// <summary>The dispositioned lines and sublots.</summary>
    public IReadOnlyList<CompletedLineResponse> Lines { get; init; } = [];
}

/// <summary>The recorded disposition of one line or sublot.</summary>
public sealed record CompletedLineResponse
{
    /// <summary>The line identifier.</summary>
    public Guid LineId { get; init; }

    /// <summary>The variant produced.</summary>
    public Guid VariantId { get; init; }

    /// <summary>The quantity of the line.</summary>
    public int Quantity { get; init; }

    /// <summary>The accepted quantity.</summary>
    public int AcceptedQuantity { get; init; }

    /// <summary>The rework quantity.</summary>
    public int ReworkQuantity { get; init; }

    /// <summary>The scrap quantity.</summary>
    public int ScrapQuantity { get; init; }

    /// <summary>The stage the line is at, which is the rework stage when units went back.</summary>
    public Guid? CurrentStageId { get; init; }

    /// <summary>The scrap reason, when units were scrapped.</summary>
    public string? ScrapReason { get; init; }
}
