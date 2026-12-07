using PenguinPlank.Contracts.Costing;

namespace PenguinPlank.Web.Api;

/// <summary>Same-origin costing API client.</summary>
public sealed class CostingApiClient : ICostingApiClient
{
    private readonly ApiRequestSender _sender;

    /// <summary>Initializes the client.</summary>
    public CostingApiClient(ApiRequestSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
    }

    /// <inheritdoc />
    public Task<ApiResult<LumberRecipeResponse>> GetRecipeAsync(Guid variantId, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<LumberRecipeResponse>($"api/v1/costing/recipes/{variantId:D}", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<LumberRecipeVariantsResponse>> ListVariantsWithRecipesAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(variantIds);
        string query = string.Join('&', variantIds.Select(id => $"variantIds={id:D}"));
        return _sender.GetAsync<LumberRecipeVariantsResponse>($"api/v1/costing/recipes/variants?{query}", cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiResult> CreateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string key, CancellationToken cancellationToken = default) =>
        _sender.SendAsync(HttpMethod.Post, $"api/v1/costing/recipes/{variantId:D}", recipe, ifMatch: null, key, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> UpdateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string eTag, CancellationToken cancellationToken = default) =>
        _sender.SendAsync(HttpMethod.Put, $"api/v1/costing/recipes/{variantId:D}", recipe, eTag, idempotencyKey: null, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<LumberEstimateResponse>> EstimateAsync(LumberOrderContract order, CancellationToken cancellationToken = default) =>
        _sender.SendAsync<LumberOrderContract, LumberEstimateResponse>(
            HttpMethod.Post, "api/v1/costing/estimate", order, ifMatch: null, idempotencyKey: null, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<LumberPlanResponse>> PlanLumberAsync(LumberOrderContract order, CancellationToken cancellationToken = default) =>
        _sender.SendAsync<LumberOrderContract, LumberPlanResponse>(
            HttpMethod.Post, "api/v1/costing/lumber-plan", order, ifMatch: null, idempotencyKey: null, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult<WoodTypeListResponse>> ListWoodTypesAsync(bool includeArchived, CancellationToken cancellationToken = default) =>
        _sender.GetAsync<WoodTypeListResponse>($"api/v1/costing/wood-types?includeArchived={(includeArchived ? "true" : "false")}", cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> CreateWoodTypeAsync(WoodTypeContract woodType, string key, CancellationToken cancellationToken = default) =>
        _sender.SendAsync(HttpMethod.Post, "api/v1/costing/wood-types", woodType, ifMatch: null, key, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResult> UpdateWoodTypeAsync(Guid id, WoodTypeContract woodType, string eTag, CancellationToken cancellationToken = default) =>
        _sender.SendAsync(HttpMethod.Put, $"api/v1/costing/wood-types/{id:D}", woodType, eTag, idempotencyKey: null, cancellationToken);
}
