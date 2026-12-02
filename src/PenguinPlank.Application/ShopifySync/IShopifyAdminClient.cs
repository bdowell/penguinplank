using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.ShopifySync;

/// <summary>The Shopify store a read-only fetch targets.</summary>
/// <param name="Account">The store domain, for example <c>example.myshopify.com</c>.</param>
/// <param name="ApiVersion">The Admin API version, for example <c>2025-01</c>.</param>
/// <param name="CredentialReference">The reference the access token is resolved from on the server.</param>
public sealed record ShopifyStore(string Account, string ApiVersion, string CredentialReference);

/// <summary>Reads the catalog and available inventory from the Shopify GraphQL Admin API. It never writes to Shopify.</summary>
public interface IShopifyAdminClient
{
    /// <summary>Fetches every product, variant, location, and available inventory level.</summary>
    /// <param name="store">The store to read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The snapshot, or a failure whose message is safe to show and holds no credential.</returns>
    Task<Result<ShopifyCatalogSnapshot>> FetchCatalogAsync(ShopifyStore store, CancellationToken cancellationToken);
}
