using PenguinPlank.Domain.Catalog.Import;

namespace UnitTests.CatalogImport.Generators;

/// <summary>Generated product definitions together with catalog facts whose keys match the file's keys.</summary>
/// <param name="Products">The product definitions of the file.</param>
/// <param name="Facts">
/// The catalog facts, suitable for <c>InMemoryImportCatalog.FromFacts</c>. Existing records, mappings, and
/// references are chosen per product and variant, so every combination of mapping and reference occurs.
/// </param>
public sealed record CatalogScenario(IReadOnlyList<ProductDefinition> Products, ImportCatalogFacts Facts);
