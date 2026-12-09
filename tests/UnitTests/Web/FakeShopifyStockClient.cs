using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Web.Api;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// A controllable Shopify stock client for component tests. Each asked-for variant gets the count in
/// <see cref="Counts"/>, or no count with the NoInventoryRecord reason; <see cref="Fail"/> makes every request fail.
/// </summary>
internal sealed class FakeShopifyStockClient : IFulfillmentApiClient
{
    /// <summary>Gets the Shopify count of each variant.</summary>
    public Dictionary<Guid, int> Counts { get; } = [];

    /// <summary>Gets or sets a value indicating whether every request fails.</summary>
    public bool Fail { get; set; }

    /// <summary>Gets the variants asked about, per request.</summary>
    public List<IReadOnlyCollection<Guid>> Requests { get; } = [];

    /// <inheritdoc />
    public Task<ApiResult<FulfillmentStockResponse>> GetStockAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default)
    {
        Requests.Add(variantIds);
        if (Fail)
        {
            return Task.FromResult(ApiResult.Failure<FulfillmentStockResponse>(new ApiError(ApiErrorKind.Server, 500, null, "Failed", null, null)));
        }

        List<FulfillmentStockItemResponse> items =
        [
            .. variantIds.Select(id => Counts.TryGetValue(id, out int count)
                ? new FulfillmentStockItemResponse(id, count, null, new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero))
                : new FulfillmentStockItemResponse(id, null, "NoInventoryRecord")),
        ];
        return Task.FromResult(ApiResult.Success(new FulfillmentStockResponse([], items)));
    }

    /// <inheritdoc />
    public Task<ApiResult<ShopifyCommitmentsResponse>> GetShopifyCommitmentsAsync(IReadOnlyCollection<Guid> faireOrderIds, CancellationToken cancellationToken = default) =>
        Task.FromResult(ApiResult.Success(new ShopifyCommitmentsResponse([])));
}
