namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>An entity mapping of the import's connection.</summary>
/// <param name="ExternalId">The external key (a namespaced <c>p:</c> or <c>v:</c> key).</param>
/// <param name="OwnerType">The internal owner type, <c>Product</c> or <c>ProductVariant</c>.</param>
/// <param name="InternalId">The internal record id.</param>
public sealed record ExistingMappingFact(string ExternalId, string OwnerType, Guid InternalId);
