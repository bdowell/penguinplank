namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The fixed settings of one import preview.</summary>
/// <param name="Platform">The platform of the Shopify connection the import is linked to.</param>
/// <param name="Account">The account of the Shopify connection.</param>
/// <param name="UnitOfMeasure">The unit of measure the Owner chose for every created variant (requirement 4.11).</param>
public sealed record ImportOptions(string Platform, string Account, string UnitOfMeasure);
