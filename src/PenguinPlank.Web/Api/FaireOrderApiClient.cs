using PenguinPlank.Contracts.Wholesale;
namespace PenguinPlank.Web.Api;
/// <summary>Same-origin Faire order catalog boundary.</summary>
public interface IFaireOrderApiClient
{
    Task<ApiResult<IReadOnlyList<FaireOrderResponse>>> ListAsync();
    Task<ApiResult<FaireImportResponse>> ImportAsync(byte[] pdf, string key, bool replaceRetailerName = false);

    /// <summary>Sets an order's retailer name by hand; a blank name clears it so a later import can fill it.</summary>
    Task<ApiResult> SetRetailerNameAsync(Guid orderId, string? retailerName, string eTag);
    Task<ApiResult> MapAsync(Guid lineId, Guid variantId, string eTag);

    /// <summary>Confirms a line's match whose catalog SKU differs from the packing slip.</summary>
    Task<ApiResult> VerifyMatchAsync(Guid lineId, string eTag);

    /// <summary>Links an order to the Shopify order it was entered as; a blank reference removes the link.</summary>
    Task<ApiResult> LinkShopifyOrderAsync(Guid orderId, string? shopifyOrderReference, string eTag);

    /// <summary>Marks an order shipped, or reopens it.</summary>
    Task<ApiResult> SetShippedAsync(Guid orderId, bool shipped, string eTag);

    /// <summary>Manually refreshes Faire orders from the API.</summary>
    Task<ApiResult<FaireOrderRefreshResponse>> RefreshAsync();

    /// <summary>Gets the current Faire order synchronization status.</summary>
    Task<ApiResult<FaireOrderSyncStatusResponse>> GetSyncStatusAsync();

/// <summary>Gets removal eligibility and planning impact for an order.</summary>
    Task<ApiResult<OrderRemovalInfoResponse>> GetRemovalInfoAsync(Guid orderId);

    /// <summary>Removes an order from Plank HQ; optionally excludes it to prevent re-import.</summary>
    Task<ApiResult> RemoveOrderAsync(Guid orderId, string etag, bool exclude);
        /// <summary>Excludes an order from production planning.</summary>
    Task<ApiResult> ExcludeOrderAsync(Guid orderId, string etag, string? reason, CancellationToken cancellationToken);

    /// <summary>Restores an excluded order back to production planning.</summary>
    Task<ApiResult> RestoreOrderAsync(Guid orderId, string etag, CancellationToken cancellationToken);
}
/// <summary>Same-origin Faire order catalog client.</summary>
public sealed class FaireOrderApiClient(ApiRequestSender sender) : IFaireOrderApiClient
{
    public Task<ApiResult<IReadOnlyList<FaireOrderResponse>>> ListAsync() =>
        sender.GetAsync<IReadOnlyList<FaireOrderResponse>>("api/v1/faire-orders", CancellationToken.None);
    public Task<ApiResult<FaireImportResponse>> ImportAsync(byte[] pdf, string key, bool replaceRetailerName = false) =>
        sender.SendBytesAsync<FaireImportResponse>(
            HttpMethod.Post, replaceRetailerName ? "api/v1/faire-orders?replaceRetailerName=true" : "api/v1/faire-orders", pdf, "application/pdf", key, CancellationToken.None);

    /// <inheritdoc />
    public Task<ApiResult> SetRetailerNameAsync(Guid orderId, string? retailerName, string eTag) =>
        sender.SendAsync(HttpMethod.Put, $"api/v1/faire-orders/{orderId:D}/retailer",
            new FaireRetailerNameContract(retailerName), eTag, null, CancellationToken.None);
    public Task<ApiResult> MapAsync(Guid lineId, Guid variantId, string eTag) =>
        sender.SendAsync(HttpMethod.Put, $"api/v1/faire-orders/lines/{lineId:D}",
            new FaireLineMappingContract(variantId), eTag, null, CancellationToken.None);

    /// <inheritdoc />
    public Task<ApiResult> VerifyMatchAsync(Guid lineId, string eTag) =>
        sender.SendAsync<object?>(HttpMethod.Put, $"api/v1/faire-orders/lines/{lineId:D}/verify-match", null, eTag, null, CancellationToken.None);

    /// <inheritdoc />
    public Task<ApiResult> LinkShopifyOrderAsync(Guid orderId, string? shopifyOrderReference, string eTag) =>
        sender.SendAsync(HttpMethod.Put, $"api/v1/faire-orders/{orderId:D}/shopify-link",
            new FaireShopifyLinkContract(shopifyOrderReference), eTag, null, CancellationToken.None);

    /// <inheritdoc />
    public Task<ApiResult> SetShippedAsync(Guid orderId, bool shipped, string eTag) =>
        sender.SendAsync(HttpMethod.Put, $"api/v1/faire-orders/{orderId:D}/status",
            new FaireOrderStatusContract(shipped), eTag, null, CancellationToken.None);

    /// <inheritdoc />
    public Task<ApiResult<FaireOrderRefreshResponse>> RefreshAsync() =>
        sender.SendCommandAsync<FaireOrderRefreshResponse>(HttpMethod.Post, "api/v1/faire-orders/refresh", null, null, CancellationToken.None);

    /// <inheritdoc />
    public Task<ApiResult<FaireOrderSyncStatusResponse>> GetSyncStatusAsync() =>
        sender.GetAsync<FaireOrderSyncStatusResponse>("api/v1/faire-orders/sync-status", CancellationToken.None);

/// <inheritdoc />
    public Task<ApiResult<OrderRemovalInfoResponse>> GetRemovalInfoAsync(Guid orderId) =>
        sender.GetAsync<OrderRemovalInfoResponse>($"api/v1/faire-orders/{orderId:D}/removal-info", CancellationToken.None);

    /// <inheritdoc />
    public Task<ApiResult> RemoveOrderAsync(Guid orderId, string etag, bool exclude) =>
        sender.SendCommandAsync(HttpMethod.Delete, $"api/v1/faire-orders/{orderId:D}?exclude={exclude.ToString().ToLowerInvariant()}",
            etag, null, CancellationToken.None);

    /// <inheritdoc />
    public Task<ApiResult> ExcludeOrderAsync(Guid orderId, string etag, string? reason, CancellationToken cancellationToken) =>
        sender.SendAsync(HttpMethod.Post, $"api/v1/faire-orders/{orderId:D}/exclude",
            new ExcludeOrderRequest(reason), etag, null, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> RestoreOrderAsync(Guid orderId, string etag, CancellationToken cancellationToken) =>
        sender.SendCommandAsync(HttpMethod.Post, $"api/v1/faire-orders/{orderId:D}/restore",
            etag, null, cancellationToken);
}
