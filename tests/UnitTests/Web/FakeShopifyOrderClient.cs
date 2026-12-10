using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Web.Api;
namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// A controllable Shopify order snapshot for component tests. <see cref="Snapshot"/> is what the page reads;
/// <see cref="OnRefresh"/> replaces it when Refresh Shopify succeeds; <see cref="RefreshError"/> makes the refresh fail.
/// Edits are recorded and applied to the snapshot.
/// </summary>
internal sealed class FakeShopifyOrderClient : IShopifyOrderApiClient
{
    /// <summary>Gets or sets the snapshot the page reads.</summary>
    public ShopifyOrdersResponse Snapshot { get; set; } = new(true, null, null, null, null, null, [], [], []);

    /// <summary>Gets or sets the snapshot a successful refresh produces, or <see langword="null"/> to keep the current one.</summary>
    public ShopifyOrdersResponse? OnRefresh { get; set; }

    /// <summary>Gets or sets the refresh failure, or <see langword="null"/> for success.</summary>
    public ApiError? RefreshError { get; set; }

    /// <summary>Gets or sets the read failure, or <see langword="null"/> for success.</summary>
    public ApiError? ReadError { get; set; }

    /// <summary>Gets the number of refreshes.</summary>
    public int Refreshes { get; private set; }

    /// <summary>Gets the ship-by dates set, per order.</summary>
    public List<(Guid OrderId, DateOnly? ShipBy, string ETag)> ShipBys { get; } = [];

    /// <summary>Gets the line matches set.</summary>
    public List<(Guid LineId, Guid? VariantId, string ETag)> Matches { get; } = [];

    /// <summary>Gets the duplicate decisions recorded.</summary>
    public List<(Guid OrderId, string Decision, string ETag)> Decisions { get; } = [];

    /// <inheritdoc />
    public Task<ApiResult<ShopifyOrdersResponse>> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ReadError is not null ? ApiResult.Failure<ShopifyOrdersResponse>(ReadError) : ApiResult.Success(Snapshot));

    /// <inheritdoc />
    public Task<ApiResult<ShopifyOrderRefreshResponse>> RefreshAsync(CancellationToken cancellationToken = default)
    {
        Refreshes++;
        if (RefreshError is not null)
        {
            return Task.FromResult(ApiResult.Failure<ShopifyOrderRefreshResponse>(RefreshError));
        }

        Snapshot = OnRefresh ?? Snapshot;
        return Task.FromResult(ApiResult.Success(new ShopifyOrderRefreshResponse(Snapshot.Orders.Count, 0, null)));
    }

    /// <inheritdoc />
    public Task<ApiResult> SetShipByAsync(Guid orderId, DateOnly? shipBy, string eTag)
    {
        ShipBys.Add((orderId, shipBy, eTag));
        Snapshot = Snapshot with { Orders = [.. Snapshot.Orders.Select(order => order.Id == orderId ? order with { PlanningShipBy = shipBy } : order)] };
        return Task.FromResult(ApiResult.Success());
    }

    /// <inheritdoc />
    public Task<ApiResult> SetLineVariantAsync(Guid lineId, Guid? variantId, string eTag)
    {
        Matches.Add((lineId, variantId, eTag));
        Snapshot = Snapshot with
        {
            Orders = [.. Snapshot.Orders.Select(order => order with
            {
                Lines = [.. order.Lines.Select(line => line.Id == lineId ? line with { VariantId = variantId, IsManualMatch = variantId is not null } : line)],
            })],
        };
        return Task.FromResult(ApiResult.Success());
    }

    /// <inheritdoc />
    public Task<ApiResult> SetDuplicateDecisionAsync(Guid orderId, string decision, string eTag)
    {
        Decisions.Add((orderId, decision, eTag));
        Snapshot = Snapshot with
        {
            Orders = [.. Snapshot.Orders.Select(order => order.Id == orderId
                ? order with { DuplicateDecision = decision, IsPlanned = decision == "Separate" && order.Closure == "Open" }
                : order)],
        };
        return Task.FromResult(ApiResult.Success());
    }
}
