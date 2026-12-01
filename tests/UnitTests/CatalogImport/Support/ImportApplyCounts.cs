namespace UnitTests.CatalogImport.Support;

/// <summary>The counts an apply reports; properties compare them with the model's before and after deltas.</summary>
public sealed record ImportApplyCounts(
    int ProductsCreated,
    int VariantsCreated,
    int ProductsUpdated,
    int VariantsUpdated,
    int MappingsCreated,
    int ExternalRefsCreated);
