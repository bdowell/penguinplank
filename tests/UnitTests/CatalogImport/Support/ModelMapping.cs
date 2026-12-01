namespace UnitTests.CatalogImport.Support;

/// <summary>An entity mapping of the connection in the <see cref="InMemoryImportCatalog"/>.</summary>
public sealed record ModelMapping(string OwnerType, string ExternalKey, Guid InternalId);
