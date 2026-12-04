namespace PenguinPlank.Contracts.Costing;

/// <summary>The editable values of a wood type.</summary>
public sealed record WoodTypeContract
{
    public string Name { get; init; } = string.Empty;
    public decimal? PricePerBoardFoot { get; init; }
    public bool IsActive { get; init; } = true;
}

/// <summary>A saved wood type and its opaque concurrency token.</summary>
public sealed record WoodTypeResponse
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public decimal? PricePerBoardFoot { get; init; }
    public bool IsActive { get; init; }
    public required string ETag { get; init; }
}

/// <summary>The Owner's list of wood types.</summary>
public sealed record WoodTypeListResponse
{
    public IReadOnlyList<WoodTypeResponse> Items { get; init; } = [];
}
