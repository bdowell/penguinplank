using PenguinPlank.Contracts.Fulfillment;
namespace PenguinPlank.Web.Api;

/// <summary>Owner-only choice of the workshop's Shopify location.</summary>
public interface IWorkshopLocationApiClient
{
    /// <summary>Lists the Shopify locations the sync has seen.</summary>
    /// <returns>The choices, with the workshop marked.</returns>
    Task<ApiResult<IReadOnlyList<ShopifyLocationChoiceResponse>>> ListAsync();

    /// <summary>Makes a Shopify location the workshop.</summary>
    /// <param name="connectionId">The Shopify connection.</param>
    /// <param name="shopifyLocationId">The Shopify location global id.</param>
    /// <returns>Success, or the failure.</returns>
    Task<ApiResult> SetAsync(Guid connectionId, string shopifyLocationId);
}

/// <summary>Same-origin client for the workshop's Shopify location.</summary>
public sealed class WorkshopLocationApiClient(ApiRequestSender sender) : IWorkshopLocationApiClient
{
    /// <inheritdoc />
    public Task<ApiResult<IReadOnlyList<ShopifyLocationChoiceResponse>>> ListAsync() =>
        sender.GetAsync<IReadOnlyList<ShopifyLocationChoiceResponse>>("api/v1/fulfillment/workshop-location", CancellationToken.None);

    /// <inheritdoc />
    public Task<ApiResult> SetAsync(Guid connectionId, string shopifyLocationId) =>
        sender.SendAsync(HttpMethod.Put, "api/v1/fulfillment/workshop-location",
            new SetWorkshopShopifyLocationContract(connectionId, shopifyLocationId), null, null, CancellationToken.None);
}
