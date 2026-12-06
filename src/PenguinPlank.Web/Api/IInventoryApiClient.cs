using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Inventory;

namespace PenguinPlank.Web.Api;

/// <summary>Typed client for the <c>/api/v1/inventory</c> endpoints: balances, movements, lookup, and stock commands.</summary>
/// <remarks>
/// Every command takes an optional <c>idempotencyKey</c>. Reuse the same key when the user retries the
/// same pending command so a request that reached the server is not applied twice. Adjustments are
/// Owner-only on the server; the client does not decide authorization.
/// </remarks>
public interface IInventoryApiClient
{
    /// <summary>Lists inventory balances.</summary>
    /// <param name="query">The filters and paging.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page of balances.</returns>
    Task<ApiResult<PagedResponse<InventoryBalanceResponse>>> ListBalancesAsync(InventoryBalanceQuery query, CancellationToken cancellationToken = default);

    /// <summary>Reads unreserved quantity at the Workshop, excluding quarantine and active Event allocations.</summary>
    /// <param name="variantId">The variant to check.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The available stock.</returns>
    Task<ApiResult<AvailableStockResponse>> GetAvailableStockAsync(Guid variantId, CancellationToken cancellationToken = default);

    /// <summary>Reads the Workshop Location, the one place stock is held, so forms can send it without asking.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The Workshop Location.</returns>
    Task<ApiResult<WorkshopLocationResponse>> GetWorkshopLocationAsync(CancellationToken cancellationToken = default);

    /// <summary>Lists inventory movements.</summary>
    /// <param name="query">The filters and paging.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page of movements.</returns>
    Task<ApiResult<PagedResponse<InventoryMovementResponse>>> ListMovementsAsync(InventoryMovementQuery query, CancellationToken cancellationToken = default);

    /// <summary>Identifies an item by SKU, barcode, or piece code without selling or moving it.</summary>
    /// <param name="code">The scanned or typed code.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The lookup result; <see cref="ItemLookupResponse.Found"/> is false when nothing matches.</returns>
    Task<ApiResult<ItemLookupResponse>> LookupItemAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>Records a stock receipt.</summary>
    /// <param name="request">The receipt.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The created movement id.</returns>
    Task<ApiResult<StockMovementCreatedResponse>> ReceiveStockAsync(ReceiveStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Transfers stock between locations.</summary>
    /// <param name="request">The transfer.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The created movement id.</returns>
    Task<ApiResult<StockMovementCreatedResponse>> TransferStockAsync(TransferStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Adjusts stock (Owner only on the server).</summary>
    /// <param name="request">The adjustment.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The created movement id.</returns>
    Task<ApiResult<StockMovementCreatedResponse>> AdjustStockAsync(AdjustStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Records damaged stock.</summary>
    /// <param name="request">The removal.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The created movement id.</returns>
    Task<ApiResult<StockMovementCreatedResponse>> RecordDamageAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Records donated stock.</summary>
    /// <param name="request">The removal.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The created movement id.</returns>
    Task<ApiResult<StockMovementCreatedResponse>> RecordDonationAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);
}
