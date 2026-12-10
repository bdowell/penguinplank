using PenguinPlank.Domain.Common;
namespace PenguinPlank.Application.ShopifySync;

/// <summary>Resolves a credential reference to the Shopify access token. The token never leaves the server.</summary>
public interface IShopifyAccessTokenProvider
{
    /// <summary>Gets a current access token for the store, requesting a new one from Shopify when needed.</summary>
    /// <param name="shopHost">The store's validated <c>*.myshopify.com</c> host.</param>
    /// <param name="credentialReference">The credential reference stored on the connection.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The token, or a failure that never contains a secret.</returns>
    Task<Result<string>> GetAccessTokenAsync(string shopHost, string credentialReference, CancellationToken cancellationToken);

    /// <summary>Drops a token Shopify refused, so the next request gets a new one (for example after new scopes are approved).</summary>
    /// <param name="shopHost">The store's host.</param>
    /// <param name="credentialReference">The credential reference.</param>
    void Forget(string shopHost, string credentialReference);
}
