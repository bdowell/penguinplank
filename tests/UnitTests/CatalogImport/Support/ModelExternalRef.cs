namespace UnitTests.CatalogImport.Support;

/// <summary>An external reference record in the <see cref="InMemoryImportCatalog"/>.</summary>
public sealed record ModelExternalRef(string Platform, string OwnerType, string ExternalId, Guid OwnerId);
