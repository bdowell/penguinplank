using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Inventory;

namespace PenguinPlank.Web.Api;

/// <summary>Default <see cref="IInventoryApiClient"/> over <see cref="ApiRequestSender"/>.</summary>
public sealed class InventoryApiClient : IInventoryApiClient
{
    private const string Inventory = "api/v1/inventory";

    private readonly ApiRequestSender _sender;

    /// <summary>Initializes the client.</summary>
    /// <param name="sender">The request sender.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sender"/> is <see langword="null"/>.</exception>
    public InventoryApiClient(ApiRequestSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    /// <inheritdoc />
    public Task<ApiResult<PagedResponse<InventoryBalanceResponse>>> ListBalancesAsync(InventoryBalanceQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _sender.GetAsync<PagedResponse<InventoryBalanceResponse>>($"{Inventory}/balances{query.ToQueryString()}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<WorkshopLocationResponse>> GetWorkshopLocationAsync(CancellationToken cancellationToken = default) =>
        _sender.GetAsync<WorkshopLocationResponse>($"{Inventory}/workshop-location", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<AvailableStockResponse>> GetAvailableStockAsync(Guid variantId, CancellationToken cancellationToken = default)
    {
        string query = QueryStringBuilder.Build([new("variantId", QueryStringBuilder.Id(variantId))]);
        return _sender.GetAsync<AvailableStockResponse>($"{Inventory}/available-stock{query}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<PagedResponse<InventoryMovementResponse>>> ListMovementsAsync(InventoryMovementQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _sender.GetAsync<PagedResponse<InventoryMovementResponse>>($"{Inventory}/movements{query.ToQueryString()}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<ItemLookupResponse>> LookupItemAsync(string code, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(code);
        string query = QueryStringBuilder.Build([new("code", code)]);
        return _sender.GetAsync<ItemLookupResponse>($"{Inventory}/lookup{query}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult<StockMovementCreatedResponse>> ReceiveStockAsync(ReceiveStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        PostAsync("receipts", request, idempotencyKey, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<StockMovementCreatedResponse>> TransferStockAsync(TransferStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        PostAsync("transfers", request, idempotencyKey, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<StockMovementCreatedResponse>> AdjustStockAsync(AdjustStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        PostAsync("adjustments", request, idempotencyKey, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<StockMovementCreatedResponse>> RecordDamageAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        PostAsync("damage", request, idempotencyKey, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<StockMovementCreatedResponse>> RecordDonationAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        PostAsync("donations", request, idempotencyKey, cancellationToken);

    private Task<ApiResult<StockMovementCreatedResponse>> PostAsync<TBody>(string segment, TBody request, string? idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _sender.SendAsync<TBody, StockMovementCreatedResponse>(
            HttpMethod.Post, $"{Inventory}/{segment}", request, ifMatch: null, idempotencyKey, cancellationToken);
    }
}
