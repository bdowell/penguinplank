using PenguinPlank.Contracts.Fulfillment;
namespace PenguinPlank.Web.Api;

/// <summary>Same-origin, read-only fulfillment stock boundary.</summary>
public interface IFulfillmentApiClient
{
    /// <summary>Reads the synced finished-goods quantities of the variants.</summary>
    /// <param name="variantIds">The variants to read.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The locations used and a quantity, or no quantity, for each variant.</returns>
    Task<ApiResult<FulfillmentStockResponse>> GetStockAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default);

    /// <summary>Reads the stock Shopify committed to the Faire orders linked to Shopify orders.</summary>
    /// <param name="faireOrderIds">The Faire orders to read; at most 50.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>One commitment, or why it is unknown, per linked order.</returns>
    Task<ApiResult<ShopifyCommitmentsResponse>> GetShopifyCommitmentsAsync(IReadOnlyCollection<Guid> faireOrderIds, CancellationToken cancellationToken = default);
}

/// <summary>Same-origin fulfillment stock client.</summary>
public sealed class FulfillmentApiClient(ApiRequestSender sender) : IFulfillmentApiClient
{
    /// <inheritdoc />
    public Task<ApiResult<FulfillmentStockResponse>> GetStockAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(variantIds);
        string query = string.Join('&', variantIds.Select(id => $"variantIds={id:D}"));
        return sender.GetAsync<FulfillmentStockResponse>($"api/v1/fulfillment/stock?{query}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<ShopifyCommitmentsResponse>> GetShopifyCommitmentsAsync(IReadOnlyCollection<Guid> faireOrderIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(faireOrderIds);
        string query = string.Join('&', faireOrderIds.Select(id => $"faireOrderIds={id:D}"));
        return sender.GetAsync<ShopifyCommitmentsResponse>($"api/v1/fulfillment/shopify-commitments?{query}", cancellationToken);
    }
}
