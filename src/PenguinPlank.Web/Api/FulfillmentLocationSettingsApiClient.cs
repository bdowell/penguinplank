using PenguinPlank.Contracts.Fulfillment;

namespace PenguinPlank.Web.Api;

/// <summary>Owner-only fulfillment location settings client.</summary>
public interface IFulfillmentLocationSettingsApiClient
{
    Task<ApiResult<IReadOnlyList<FulfillmentLocationSettingResponse>>> ListAsync();
    Task<ApiResult> SetAsync(Guid id, bool enabled, string eTag);
}

public sealed class FulfillmentLocationSettingsApiClient(ApiRequestSender sender) : IFulfillmentLocationSettingsApiClient
{
    public Task<ApiResult<IReadOnlyList<FulfillmentLocationSettingResponse>>> ListAsync() =>
        sender.GetAsync<IReadOnlyList<FulfillmentLocationSettingResponse>>("api/v1/fulfillment/locations", CancellationToken.None);

    public Task<ApiResult> SetAsync(Guid id, bool enabled, string eTag) =>
        sender.SendAsync(HttpMethod.Put, $"api/v1/fulfillment/locations/{id:D}",
            new SetFulfillmentLocationContract(enabled), eTag, null, CancellationToken.None);
}
