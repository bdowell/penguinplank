using PenguinPlank.Contracts.Sales;

namespace PenguinPlank.Web.Api;

/// <summary>Default <see cref="ISalesApiClient"/> over <see cref="ApiRequestSender"/>.</summary>
public sealed class SalesApiClient : ISalesApiClient
{
    private const string Sales = "api/v1/sales";

    private readonly ApiRequestSender _sender;

    /// <summary>Initializes the client.</summary>
    /// <param name="sender">The request sender.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sender"/> is <see langword="null"/>.</exception>
    public SalesApiClient(ApiRequestSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    /// <inheritdoc />
    public Task<ApiResult<SaleResponse>> GetSaleAsync(Guid saleId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<SaleResponse>($"{Sales}/{saleId:D}", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<SaleResponse>> RecordSaleAsync(SaleContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<SaleContract, SaleResponse>(HttpMethod.Post, Sales, request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<SaleReturnResponse>> RecordReturnAsync(Guid saleId, SaleReturnContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<SaleReturnContract, SaleReturnResponse>(
            HttpMethod.Post, $"{Sales}/{saleId:D}/returns", request, ifMatch: null, idempotencyKey, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<SaleReversalResponse>> ReverseSaleAsync(Guid saleId, SaleReversalContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<SaleReversalContract, SaleReversalResponse>(
            HttpMethod.Post, $"{Sales}/{saleId:D}/reversal", request, ifMatch: null, idempotencyKey, cancellationToken);
    }
}
