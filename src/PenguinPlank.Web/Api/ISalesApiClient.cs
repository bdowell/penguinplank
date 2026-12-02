using PenguinPlank.Contracts.Sales;

namespace PenguinPlank.Web.Api;

/// <summary>Typed client for the sale endpoints: record a sale, return items, and reverse a sale.</summary>
/// <remarks>
/// A sale is successful only when the returned result is a success; callers must not show a sale as
/// recorded before then. Reuse the same idempotency key when the user retries the same pending sale.
/// Reversal is Owner only on the server.
/// </remarks>
public interface ISalesApiClient
{
    /// <summary>Gets a sale.</summary>
    /// <param name="saleId">The sale id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The sale.</returns>
    Task<ApiResult<SaleResponse>> GetSaleAsync(Guid saleId, CancellationToken cancellationToken = default);

    /// <summary>Records a sale.</summary>
    /// <param name="request">The sale.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The recorded sale.</returns>
    Task<ApiResult<SaleResponse>> RecordSaleAsync(SaleContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Records a return against a sale line.</summary>
    /// <param name="saleId">The sale id.</param>
    /// <param name="request">The return.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The recorded return.</returns>
    Task<ApiResult<SaleReturnResponse>> RecordReturnAsync(Guid saleId, SaleReturnContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Reverses a sale (Owner only on the server).</summary>
    /// <param name="saleId">The sale id.</param>
    /// <param name="request">The reversal reason.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The recorded reversal.</returns>
    Task<ApiResult<SaleReversalResponse>> ReverseSaleAsync(Guid saleId, SaleReversalContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);
}
