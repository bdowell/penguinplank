namespace PenguinPlank.Contracts.Costing;

/// <summary>One wood strip group in a saved recipe.</summary>
public sealed record LumberStripContract
{
    public string Wood { get; init; } = string.Empty;
    public int Count { get; init; }
    public decimal WidthInches { get; init; }
    public decimal? PricePerBoardFoot { get; init; }
}

/// <summary>One separately milled piece of a product: its grain, finished dimensions, waste and strip groups.</summary>
public sealed record LumberPartContract
{
    public string Name { get; init; } = string.Empty;
    public int Quantity { get; init; } = 1;
    public string Grain { get; init; } = string.Empty;
    public decimal LengthInches { get; init; }
    public decimal WidthInches { get; init; }
    public decimal ThicknessInches { get; init; }
    public decimal WastePercent { get; init; }
    public IReadOnlyList<LumberStripContract> Strips { get; init; } = [];
}

/// <summary>The parts that make up one finished product for a catalog variant.</summary>
public sealed record LumberRecipeContract
{
    public IReadOnlyList<LumberPartContract> Parts { get; init; } = [];
}

/// <summary>A saved recipe and its opaque concurrency token.</summary>
public sealed record LumberRecipeResponse
{
    public required Guid VariantId { get; init; }
    public required LumberRecipeContract Recipe { get; init; }
    public required string ETag { get; init; }
}

/// <summary>A variant and quantity to estimate.</summary>
public sealed record LumberOrderLineContract
{
    public Guid VariantId { get; init; }
    public int Quantity { get; init; }
}

/// <summary>An order made up of saved variant recipes.</summary>
public sealed record LumberOrderContract
{
    public IReadOnlyList<LumberOrderLineContract> Items { get; init; } = [];
}

/// <summary>An estimated purchasing requirement for one wood and price.</summary>
public sealed record LumberRequirementContract
{
    public required string Wood { get; init; }
    public decimal PricePerBoardFoot { get; init; }
    public decimal BoardFeet { get; init; }
    public decimal Cost { get; init; }
}

/// <summary>The estimated lumber required for an order.</summary>
public sealed record LumberEstimateResponse
{
    public IReadOnlyList<LumberRequirementContract> Requirements { get; init; } = [];
}

/// <summary>The requested variants that already have a saved lumber recipe.</summary>
public sealed record LumberRecipeVariantsResponse
{
    public IReadOnlyList<Guid> VariantIds { get; init; } = [];
}
