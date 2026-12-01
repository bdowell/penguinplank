namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The catalog facts about one existing product that the planner needs.</summary>
/// <param name="ProductId">The product id.</param>
/// <param name="Name">The product name.</param>
/// <param name="Category">The category, or <see langword="null"/>.</param>
/// <param name="PublicDescription">The public description, or <see langword="null"/>.</param>
/// <param name="IsArchived">Whether the product is archived.</param>
public sealed record ExistingProductFact(
    Guid ProductId,
    string Name,
    string? Category,
    string? PublicDescription,
    bool IsArchived);
