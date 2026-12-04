using PenguinPlank.Contracts.Wholesale;

namespace PenguinPlank.Web.Api;

/// <summary>Same-origin Faire order catalog boundary.</summary>
public interface IFaireOrderApiClient
{
    Task<ApiResult<IReadOnlyList<FaireOrderResponse>>> ListAsync();
    Task<ApiResult<FaireImportResponse>> ImportAsync(byte[] pdf, string key);
    Task<ApiResult> MapAsync(Guid lineId, Guid variantId, string eTag);
}

/// <summary>Same-origin Faire order catalog client.</summary>
public sealed class FaireOrderApiClient(ApiRequestSender sender) : IFaireOrderApiClient
{
    public Task<ApiResult<IReadOnlyList<FaireOrderResponse>>> ListAsync() =>
        sender.GetAsync<IReadOnlyList<FaireOrderResponse>>("api/v1/faire-orders", CancellationToken.None);

    public Task<ApiResult<FaireImportResponse>> ImportAsync(byte[] pdf, string key) =>
        sender.SendBytesAsync<FaireImportResponse>(HttpMethod.Post, "api/v1/faire-orders", pdf, "application/pdf", key, CancellationToken.None);

    public Task<ApiResult> MapAsync(Guid lineId, Guid variantId, string eTag) =>
        sender.SendAsync(HttpMethod.Put, $"api/v1/faire-orders/lines/{lineId:D}",
            new FaireLineMappingContract(variantId), eTag, null, CancellationToken.None);
}
