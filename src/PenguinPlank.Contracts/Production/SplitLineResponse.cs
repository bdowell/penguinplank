namespace PenguinPlank.Contracts.Production;

/// <summary>The result of splitting a batch line.</summary>
public sealed record SplitLineResponse
{
    /// <summary>The line that was split.</summary>
    public Guid ParentLineId { get; init; }

    /// <summary>The parent line's new row version.</summary>
    public string ParentETag { get; init; } = string.Empty;

    /// <summary>The created sublots in the order requested.</summary>
    public IReadOnlyList<SublotResponse> Sublots { get; init; } = [];
}

/// <summary>One sublot created by a split.</summary>
public sealed record SublotResponse
{
    /// <summary>The sublot identifier.</summary>
    public Guid LineId { get; init; }

    /// <summary>The sublot quantity.</summary>
    public int PlannedQuantity { get; init; }

    /// <summary>The sublot's row version, to send as <c>If-Match</c> on its first change.</summary>
    public string ETag { get; init; } = string.Empty;
}
