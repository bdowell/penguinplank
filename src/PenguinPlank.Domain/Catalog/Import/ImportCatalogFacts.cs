namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The current catalog state the planner compares a file against.</summary>
/// <param name="Products">Existing products.</param>
/// <param name="Variants">Existing variants.</param>
/// <param name="Mappings">Mappings of this connection only.</param>
/// <param name="ExternalRefs">External references on the connection platform only.</param>
public sealed record ImportCatalogFacts(
    IReadOnlyList<ExistingProductFact> Products,
    IReadOnlyList<ExistingVariantFact> Variants,
    IReadOnlyList<ExistingMappingFact> Mappings,
    IReadOnlyList<ExistingExternalRefFact> ExternalRefs);
