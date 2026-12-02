namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Adds external references from products and variants to a platform identifier. The caller owns the save
/// through <see cref="Common.ITransactionRunner"/>, so references commit or roll back with the rest of an apply.
/// </summary>
public interface IExternalReferenceStore
{
    /// <summary>Adds a product external reference.</summary>
    /// <param name="productId">The internal product.</param>
    /// <param name="platform">The external platform.</param>
    /// <param name="externalId">The external key, the same value as the product's mapping.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the reference is added.</returns>
    Task AddProductRefAsync(Guid productId, string platform, string externalId, CancellationToken cancellationToken);

    /// <summary>Adds a variant external reference.</summary>
    /// <param name="variantId">The internal variant.</param>
    /// <param name="platform">The external platform.</param>
    /// <param name="externalId">The external key, the same value as the variant's mapping.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the reference is added.</returns>
    Task AddVariantRefAsync(Guid variantId, string platform, string externalId, CancellationToken cancellationToken);
}
