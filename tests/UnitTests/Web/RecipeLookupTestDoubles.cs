using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Web.Api;

namespace PenguinPlank.UnitTests.Web;

/// <summary>A costing client whose only working call is the variants-with-recipes lookup.</summary>
internal sealed class RecipeLookupCostingClient : ICostingApiClient
{
    public HashSet<Guid> Recipes { get; } = [];

    public List<Guid[]> LookupCalls { get; } = [];

    public bool LookupFails { get; set; }

    public Task<ApiResult<LumberRecipeVariantsResponse>> ListVariantsWithRecipesAsync(
        IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default)
    {
        LookupCalls.Add([.. variantIds]);
        return Task.FromResult(LookupFails
            ? ApiResult.Failure<LumberRecipeVariantsResponse>(new ApiError(ApiErrorKind.Connectivity, null, null, "error", null, null))
            : ApiResult.Success(new LumberRecipeVariantsResponse { VariantIds = [.. variantIds.Where(Recipes.Contains)] }));
    }

    public Task<ApiResult<LumberRecipeResponse>> GetRecipeAsync(Guid variantId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult> CreateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string key, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult> UpdateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string eTag, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<LumberEstimateResponse>> EstimateAsync(LumberOrderContract order, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<LumberPlanResponse>> PlanLumberAsync(LumberOrderContract order, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<WoodTypeListResponse>> ListWoodTypesAsync(bool includeArchived, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult> CreateWoodTypeAsync(WoodTypeContract woodType, string key, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult> UpdateWoodTypeAsync(Guid id, WoodTypeContract woodType, string eTag, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

/// <summary>An auth client that reports a signed-in user with a fixed role.</summary>
internal sealed class FixedRoleAuthClient(string role) : IAuthApiClient
{
    public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "user@example.test", Role = role }));

    public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

/// <summary>A catalog client that serves one fixed list of variants.</summary>
internal sealed class VariantListCatalogClient(IReadOnlyList<VariantResponse> variants) : ICatalogApiClient
{
    public Task<ApiResult<PagedResponse<VariantResponse>>> ListVariantsAsync(VariantListQuery query, CancellationToken cancellationToken = default) =>
        Task.FromResult(ApiResult.Success(new PagedResponse<VariantResponse>
        {
            Items = variants,
            TotalCount = variants.Count,
            PageNumber = 1,
            PageSize = 200,
        }));

    public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<ProductResponse>> GetProductAsync(Guid productId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<CreatedResource>> CreateProductAsync(CreateProductContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult> UpdateProductAsync(Guid productId, UpdateProductContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<VariantResponse>> GetVariantAsync(Guid variantId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<CreatedResource>> CreateVariantAsync(CreateVariantContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult> UpdateVariantAsync(Guid variantId, UpdateVariantContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<PagedResponse<PieceResponse>>> ListPiecesAsync(PieceListQuery query, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<PieceResponse>> GetPieceAsync(Guid pieceId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<CreatedResource>> CreatePieceAsync(CreatePieceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> ListWoodSpeciesAsync(CancellationToken cancellationToken = default) =>

        Task.FromResult(ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>([]));


    public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}
