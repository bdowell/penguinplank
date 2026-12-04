using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Costing;

namespace PenguinPlank.UnitTests.Web;

public sealed class LumberCostingComponentTests : IDisposable
{
    private readonly BunitContext _context = new();
    private readonly CostingClient _costing = new();
    private readonly Guid _first = Guid.NewGuid();
    private readonly Guid _second = Guid.NewGuid();

    public LumberCostingComponentTests()
    {
        _context.Services.AddSingleton<ICatalogApiClient>(new CatalogClient([Variant(_first, "FIRST"), Variant(_second, "SECOND")]));
        _context.Services.AddSingleton<ICostingApiClient>(_costing);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new Keys());
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Save_NewRecipe_LoadsSavedVersionForOrder()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        page.Find("#recipe-length").Change("12");
        page.Find("#recipe-width").Change("12");
        page.Find("#recipe-thickness").Change("1");
        page.Find("#wood-0").Change("Maple");
        page.Find("#width-0").Change("12");
        page.Find("#price-0").Change("10");
        page.FindAll("form")[1].Submit();

        Assert.Contains("Recipe saved.", page.Markup, StringComparison.Ordinal);
        Assert.Equal("Maple", Assert.Single(_costing.Created).Strips[0].Wood);
        Button(page, "Add saved recipe to order").Click();
        Assert.Contains("FIRST", page.Find("#order-heading").ParentElement!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_ConfirmedButReloadFails_RequiresReopeningBeforeAnotherSave()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.Connectivity));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        page.Find("#recipe-length").Change("12");
        page.Find("#recipe-width").Change("12");
        page.Find("#recipe-thickness").Change("1");
        page.Find("#wood-0").Change("Maple");
        page.Find("#width-0").Change("12");
        page.Find("#price-0").Change("10");
        page.FindAll("form")[1].Submit();

        Assert.Contains("Recipe saved, but could not be reloaded", page.Markup, StringComparison.Ordinal);
        Assert.True(Button(page, "Save recipe").HasAttribute("disabled"));
        Assert.Equal("Maple", Assert.Single(_costing.Created).Strips[0].Wood);
    }

    [Fact]
    public void Save_UnknownOutcome_RequiresReopeningAndDoesNotClaimSuccess()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        _costing.CreateResult = ApiResult.Failure(new ApiError(ApiErrorKind.Connectivity, null, null, "error", null, null));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        page.FindAll("form")[1].Submit();

        Assert.Contains("The save could not be confirmed", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Recipe saved.", page.Markup, StringComparison.Ordinal);
        Assert.True(Button(page, "Save recipe").HasAttribute("disabled"));
    }

    [Fact]
    public void Estimate_TwoSavedVariants_UsesQuantitiesAndShowsPreciseRates()
    {
        _costing.Reads.Enqueue(Saved(_first));
        _costing.Reads.Enqueue(Saved(_second));
        _costing.Estimate = ApiResult.Success(new LumberEstimateResponse
        {
            Requirements = [new() { Wood = "MAPLE", PricePerBoardFoot = 10.123456m, BoardFeet = 3, Cost = 30.370368m }],
        });
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        Button(page, "Add saved recipe to order").Click();
        Open(page, _second);
        Button(page, "Add saved recipe to order").Click();
        page.Find($"#quantity-{_first:N}").Change("2");
        Button(page, "Calculate order").Click();

        LumberOrderContract order = Assert.Single(_costing.Orders);
        Assert.Equal(2, order.Items.Single(item => item.VariantId == _first).Quantity);
        Assert.Equal(1, order.Items.Single(item => item.VariantId == _second).Quantity);
        Assert.Contains("10.123456", page.Markup, StringComparison.Ordinal);
        Assert.Contains("30.37", page.Markup, StringComparison.Ordinal);
    }

    private static void Open(IRenderedComponent<LumberCosting> page, Guid id)
    {
        page.Find("#costing-variant").Change(id.ToString());
        Button(page, "Open recipe").Click();
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<LumberCosting> page, string text) =>
        page.FindAll("button").Single(button => button.TextContent.Trim() == text);

    private static ApiResult<T> Failure<T>(ApiErrorKind kind) =>
        ApiResult.Failure<T>(new ApiError(kind, null, null, "error", null, null));

    private static ApiResult<LumberRecipeResponse> Saved(Guid variant) => ApiResult.Success(new LumberRecipeResponse
    {
        VariantId = variant, ETag = "\"version\"",
        Recipe = new LumberRecipeContract
        {
            Grain = "Edge", LengthInches = 12, WidthInches = 12, ThicknessInches = 1,
            Strips = [new() { Wood = "Maple", Count = 1, WidthInches = 12, PricePerBoardFoot = 10 }],
        },
    });

    private static VariantResponse Variant(Guid id, string sku) => new()
    {
        VariantId = id, ProductId = Guid.NewGuid(), Sku = sku, TrackingMode = "Quantity", UnitOfMeasure = "each",
        Currency = "USD", IsActive = true, ETag = "\"variant\"",
    };

    private sealed class Keys : IIdempotencyKeyGenerator
    {
        public string NewKey() => Guid.NewGuid().ToString();
    }

    private sealed class CostingClient : ICostingApiClient
    {
        public Queue<ApiResult<LumberRecipeResponse>> Reads { get; } = new();
        public List<LumberRecipeContract> Created { get; } = [];
        public List<LumberOrderContract> Orders { get; } = [];
        public ApiResult CreateResult { get; set; } = ApiResult.Success();
        public ApiResult<LumberEstimateResponse>? Estimate { get; set; }
        public Task<ApiResult<LumberRecipeResponse>> GetRecipeAsync(Guid variantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Reads.Dequeue());
        public Task<ApiResult> CreateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string key, CancellationToken cancellationToken = default)
        {
            Created.Add(recipe);
            return Task.FromResult(CreateResult);
        }
        public Task<ApiResult> UpdateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string eTag, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ApiResult<LumberEstimateResponse>> EstimateAsync(LumberOrderContract order, CancellationToken cancellationToken = default)
        {
            Orders.Add(order);
            return Task.FromResult(Estimate!);
        }
    }

    private sealed class CatalogClient(IReadOnlyList<VariantResponse> variants) : ICatalogApiClient
    {
        public Task<ApiResult<PagedResponse<VariantResponse>>> ListVariantsAsync(VariantListQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new PagedResponse<VariantResponse> { Items = variants, TotalCount = variants.Count, PageNumber = 1, PageSize = 50 }));
        public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<ProductResponse>> GetProductAsync(Guid productId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<CreatedResource>> CreateProductAsync(CreateProductContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult> UpdateProductAsync(Guid productId, UpdateProductContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<VariantResponse>> GetVariantAsync(Guid variantId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<CreatedResource>> CreateVariantAsync(CreateVariantContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult> UpdateVariantAsync(Guid variantId, UpdateVariantContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<PagedResponse<PieceResponse>>> ListPiecesAsync(PieceListQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<PieceResponse>> GetPieceAsync(Guid pieceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<CreatedResource>> CreatePieceAsync(CreatePieceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
