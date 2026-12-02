namespace PenguinPlank.Application.ShopifySync;

/// <summary>Resolves a credential reference to the Shopify access token. The token never leaves the server.</summary>
public interface IShopifyAccessTokenProvider
{
    /// <summary>Gets the access token for a reference, or <see langword="null"/> when none is configured.</summary>
    /// <param name="credentialReference">The credential reference stored on the connection.</param>
    string? GetAccessToken(string credentialReference);
}
