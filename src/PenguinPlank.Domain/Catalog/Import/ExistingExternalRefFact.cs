namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>A product or variant external reference on the connection platform.</summary>
/// <param name="ExternalId">The external key.</param>
/// <param name="OwnerType">The owner type, <c>Product</c> or <c>ProductVariant</c>.</param>
/// <param name="OwnerId">The product or variant id that holds the reference.</param>
public sealed record ExistingExternalRefFact(string ExternalId, string OwnerType, Guid OwnerId);
