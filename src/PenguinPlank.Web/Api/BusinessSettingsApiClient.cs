using PenguinPlank.Contracts.Administration;

namespace PenguinPlank.Web.Api;

/// <summary>Owner-only business settings client.</summary>
public interface IBusinessSettingsApiClient
{
    Task<ApiResult<BusinessSettingsResponse>> GetAsync(CancellationToken cancellationToken = default);
    Task<ApiResult<BusinessSettingsResponse>> UpdateAsync(UpdateBusinessSettingsContract settings, string eTag, CancellationToken cancellationToken = default);
}

/// <summary>Same-origin business settings client.</summary>
public sealed class BusinessSettingsApiClient(ApiRequestSender sender) : IBusinessSettingsApiClient
{
    public Task<ApiResult<BusinessSettingsResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        sender.GetAsync<BusinessSettingsResponse>("api/v1/settings", cancellationToken);

    public Task<ApiResult<BusinessSettingsResponse>> UpdateAsync(UpdateBusinessSettingsContract settings, string eTag, CancellationToken cancellationToken = default) =>
        sender.SendAsync<UpdateBusinessSettingsContract, BusinessSettingsResponse>(
            HttpMethod.Patch, "api/v1/settings", settings, eTag, null, cancellationToken);
}
