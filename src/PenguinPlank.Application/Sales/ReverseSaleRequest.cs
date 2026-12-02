namespace PenguinPlank.Application.Sales;

/// <summary>The inputs of a sale reversal command.</summary>
public sealed record ReverseSaleRequest
{
    /// <summary>The sale to reverse. Required and non-empty.</summary>
    public required Guid SaleId { get; init; }

    /// <summary>An optional reason, recorded on the compensating movement.</summary>
    public string? Reason { get; init; }
}
