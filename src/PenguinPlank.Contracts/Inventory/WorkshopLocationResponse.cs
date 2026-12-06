namespace PenguinPlank.Contracts.Inventory;

/// <summary>The Workshop Location, the one place the business holds stock.</summary>
public sealed record WorkshopLocationResponse
{
    /// <summary>The Workshop Location identifier.</summary>
    public required Guid LocationId { get; init; }
}
