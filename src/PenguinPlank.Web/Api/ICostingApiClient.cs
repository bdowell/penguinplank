using PenguinPlank.Contracts.Costing;

namespace PenguinPlank.Web.Api;

/// <summary>Owner-only lumber recipe and estimate API.</summary>
public interface ICostingApiClient
{
    Task<ApiResult<LumberRecipeResponse>> GetRecipeAsync(Guid variantId, CancellationToken cancellationToken = default);
    Task<ApiResult<LumberRecipeVariantsResponse>> ListVariantsWithRecipesAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default);
    Task<ApiResult> CreateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string key, CancellationToken cancellationToken = default);
    Task<ApiResult> UpdateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string eTag, CancellationToken cancellationToken = default);
    Task<ApiResult<LumberEstimateResponse>> EstimateAsync(LumberOrderContract order, CancellationToken cancellationToken = default);
    Task<ApiResult<WoodTypeListResponse>> ListWoodTypesAsync(bool includeArchived, CancellationToken cancellationToken = default);
    Task<ApiResult> CreateWoodTypeAsync(WoodTypeContract woodType, string key, CancellationToken cancellationToken = default);
    Task<ApiResult> UpdateWoodTypeAsync(Guid id, WoodTypeContract woodType, string eTag, CancellationToken cancellationToken = default);
}
