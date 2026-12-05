using PenguinPlank.Contracts.ShopifySync;

namespace PenguinPlank.Web.Api;

/// <summary>Reads and explicitly updates Shopify inventory for a linked variant.</summary>
public interface IShopifyInventoryApiClient
{
    Task<ApiResult<ShopifyInventoryResponse>> GetAsync(Guid connectionId, Guid variantId, CancellationToken cancellationToken);

    Task<ApiResult<ShopifyInventoryUpdateResponse>> SetAsync(
        Guid connectionId, Guid variantId, ShopifyInventoryUpdateContract request, CancellationToken cancellationToken);
}

/// <summary>Same-origin Shopify inventory API client.</summary>
public sealed class ShopifyInventoryApiClient(ApiRequestSender sender) : IShopifyInventoryApiClient
{
    public Task<ApiResult<ShopifyInventoryResponse>> GetAsync(Guid connectionId, Guid variantId, CancellationToken cancellationToken) =>
        sender.GetAsync<ShopifyInventoryResponse>(Path(connectionId, variantId), cancellationToken);

    public Task<ApiResult<ShopifyInventoryUpdateResponse>> SetAsync(
        Guid connectionId, Guid variantId, ShopifyInventoryUpdateContract request, CancellationToken cancellationToken) =>
        sender.SendAsync<ShopifyInventoryUpdateContract, ShopifyInventoryUpdateResponse>(
            HttpMethod.Post, Path(connectionId, variantId), request, ifMatch: null, idempotencyKey: null, cancellationToken);

    private static string Path(Guid connectionId, Guid variantId) =>
        $"api/v1/shopify-sync/connections/{connectionId:D}/variants/{variantId:D}/inventory";
}
