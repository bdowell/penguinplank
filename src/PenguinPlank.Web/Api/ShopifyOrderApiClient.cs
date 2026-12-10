using PenguinPlank.Contracts.Fulfillment;
namespace PenguinPlank.Web.Api;

/// <summary>Same-origin boundary for the local Shopify order snapshot. Nothing here changes Shopify.</summary>
public interface IShopifyOrderApiClient
{
    /// <summary>Reads the snapshot for planning.</summary>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The snapshot.</returns>
    Task<ApiResult<ShopifyOrdersResponse>> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads open Shopify orders again.</summary>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What changed, or why nothing did.</returns>
    Task<ApiResult<ShopifyOrderRefreshResponse>> RefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>Sets or clears an order's planning ship-by date.</summary>
    /// <param name="orderId">The local order.</param>
    /// <param name="shipBy">The date, or <see langword="null"/>.</param>
    /// <param name="eTag">The order's version.</param>
    /// <returns>The outcome.</returns>
    Task<ApiResult> SetShipByAsync(Guid orderId, DateOnly? shipBy, string eTag);

    /// <summary>Sets or clears a line's catalog match.</summary>
    /// <param name="lineId">The local line.</param>
    /// <param name="variantId">The variant, or <see langword="null"/> to use the Shopify link.</param>
    /// <param name="eTag">The line's version.</param>
    /// <returns>The outcome.</returns>
    Task<ApiResult> SetLineVariantAsync(Guid lineId, Guid? variantId, string eTag);

    /// <summary>Records whether a suspected Faire duplicate is separate.</summary>
    /// <param name="orderId">The local order.</param>
    /// <param name="decision">None or Separate.</param>
    /// <param name="eTag">The order's version.</param>
    /// <returns>The outcome.</returns>
    Task<ApiResult> SetDuplicateDecisionAsync(Guid orderId, string decision, string eTag);
}

/// <summary>Same-origin Shopify order client.</summary>
public sealed class ShopifyOrderApiClient(ApiRequestSender sender) : IShopifyOrderApiClient
{
    private const string BasePath = "api/v1/fulfillment/shopify-orders";

    /// <inheritdoc />
    public Task<ApiResult<ShopifyOrdersResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        sender.GetAsync<ShopifyOrdersResponse>(BasePath, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<ShopifyOrderRefreshResponse>> RefreshAsync(CancellationToken cancellationToken = default) =>
        sender.SendCommandAsync<ShopifyOrderRefreshResponse>(HttpMethod.Post, BasePath + "/refresh", null, null, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> SetShipByAsync(Guid orderId, DateOnly? shipBy, string eTag) =>
        sender.SendAsync(HttpMethod.Put, $"{BasePath}/{orderId:D}/ship-by", new SetShopifyOrderShipByContract(shipBy), eTag, null, CancellationToken.None);

    /// <inheritdoc />
    public Task<ApiResult> SetLineVariantAsync(Guid lineId, Guid? variantId, string eTag) =>
        sender.SendAsync(HttpMethod.Put, $"{BasePath}/lines/{lineId:D}/variant", new SetShopifyOrderLineVariantContract(variantId), eTag, null, CancellationToken.None);

    /// <inheritdoc />
    public Task<ApiResult> SetDuplicateDecisionAsync(Guid orderId, string decision, string eTag) =>
        sender.SendAsync(HttpMethod.Put, $"{BasePath}/{orderId:D}/duplicate-decision", new SetShopifyDuplicateDecisionContract(decision), eTag, null, CancellationToken.None);
}
