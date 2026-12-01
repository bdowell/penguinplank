using System.Reflection;
using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Catalog;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for the product, variant, and piece create forms (requirements 14, 15, 16):
/// client-side problems and focus, busy state, connectivity loss with key reuse, rejected values kept,
/// duplicate-value errors beside their fields, the Draft and tracking statements, eligible selector
/// choices, and availability to Staff and Owner.
/// </summary>
public sealed class CatalogCreateComponentTests : IDisposable
{
    private static readonly Guid s_productId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_archivedProductId = Guid.Parse("11111111-1111-1111-1111-222222222222");
    private static readonly Guid s_serializedVariantId = Guid.Parse("22222222-2222-2222-2222-111111111111");
    private static readonly Guid s_inactiveVariantId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid s_quantityVariantId = Guid.Parse("22222222-2222-2222-2222-333333333333");
    private static readonly Guid s_createdId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private readonly BunitContext _context = new();
    private readonly FakeCatalogApiClient _api = new();

    public CatalogCreateComponentTests()
    {
        _context.Services.AddSingleton<ICatalogApiClient>(_api);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
    }

    public void Dispose() => _context.Dispose();

    // ---- ProductCreate ----

    [Fact]
    public void ProductCreate_Render_StatesNewProductIsDraftAndNotPublic()
    {
        IRenderedComponent<ProductCreate> page = _context.Render<ProductCreate>();

        Assert.Equal("A new product is created in Draft and is not public.", page.Find("#product-create-draft-note").TextContent);
    }

    [Fact]
    public void ProductCreate_BlankName_ListsProblemInAlertFocusesNameAndSendsNothing()
    {
        IRenderedComponent<ProductCreate> page = _context.Render<ProductCreate>();
        string nameReference = ElementReferenceId(page, "#product-name");

        page.Find("#product-name").Input("   ");
        page.Find("form").Submit();

        IElement alert = page.Find("div[role='alert']");
        Assert.Contains("Name is required.", alert.TextContent, StringComparison.Ordinal);
        Assert.Equal(nameReference, FocusedReferenceId());
        Assert.Empty(_api.ProductCreates);
    }

    [Fact]
    public async Task ProductCreate_WhileSaving_DisablesSubmitAndMarksFormBusyAsync()
    {
        var gate = new TaskCompletionSource<ApiResult<CreatedResource>>();
        _api.ProductCreateGate = gate;
        IRenderedComponent<ProductCreate> page = _context.Render<ProductCreate>();
        page.Find("#product-name").Input("Plank");

        page.Find("form").Submit();

        Assert.Equal("true", page.Find("form").GetAttribute("aria-busy"));
        Assert.True(page.Find("button[type='submit']").HasAttribute("disabled"));
        Assert.True(page.Find("fieldset").HasAttribute("disabled"));

        gate.SetResult(ApiResult.Success(new CreatedResource { Id = s_createdId }));
        await page.WaitForAssertionAsync(
            () => Assert.EndsWith($"catalog/products/{s_createdId}", _context.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ProductCreate_ConnectivityLoss_KeepsValuesAndRetryReusesSameKeyAsync()
    {
        _api.ProductCreateResults.Enqueue(ApiResult.Failure<CreatedResource>(Error(ApiErrorKind.Connectivity)));
        _api.ProductCreateResults.Enqueue(ApiResult.Success(new CreatedResource { Id = s_createdId }));
        IRenderedComponent<ProductCreate> page = _context.Render<ProductCreate>();
        page.Find("#product-name").Input("Plank");

        page.Find("form").Submit();

        Assert.Contains("nothing is queued", page.Markup, StringComparison.Ordinal);
        Assert.Equal("Plank", page.Find("#product-name").GetAttribute("value"));
        IElement retry = FindButton(page, "Try again", index: 0);
        Assert.False(retry.HasAttribute("disabled"));

        retry.Click();
        await page.WaitForAssertionAsync(
            () => Assert.EndsWith($"catalog/products/{s_createdId}", _context.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

        Assert.Equal(["key-1", "key-1"], _api.ProductCreates.Select(call => call.Key));
    }

    [Fact]
    public void ProductCreate_ValidationRejected_KeepsEnteredValuesAndShowsServerMessage()
    {
        _api.ProductCreateResults.Enqueue(ApiResult.Failure<CreatedResource>(Error(ApiErrorKind.Validation, detail: "Category is not allowed.")));
        IRenderedComponent<ProductCreate> page = _context.Render<ProductCreate>();
        page.Find("#product-name").Input("Plank");
        page.Find("#product-category").Input("Odd");

        page.Find("form").Submit();

        Assert.Contains("Category is not allowed.", page.Markup, StringComparison.Ordinal);
        Assert.Equal("Plank", page.Find("#product-name").GetAttribute("value"));
        Assert.Equal("Odd", page.Find("#product-category").GetAttribute("value"));
    }

    // ---- VariantCreate ----

    [Fact]
    public void VariantCreate_Render_StatesTrackingModeRuleAndOffersBothModesWithoutDefault()
    {
        IRenderedComponent<VariantCreate> page = RenderVariantCreate();

        Assert.Equal("Tracking mode cannot be changed after stock history exists for the variant.", page.Find("#variant-create-tracking-note").TextContent);
        IElement tracking = page.Find("#variant-tracking");
        Assert.Equal(["", "Serialized", "Quantity"], tracking.QuerySelectorAll("option").Select(option => option.GetAttribute("value")!));
        Assert.Equal(string.Empty, tracking.GetAttribute("value") ?? string.Empty);
    }

    [Fact]
    public void VariantCreate_ProductSelector_ListsOnlyActiveProducts()
    {
        IRenderedComponent<VariantCreate> page = RenderVariantCreate();

        string[] values = page.Find("#variant-product").QuerySelectorAll("option").Select(option => option.GetAttribute("value")!).ToArray();

        Assert.Equal(["", s_productId.ToString()], values);
    }

    [Fact]
    public void VariantCreate_MissingRequiredFields_ListsProblemsFocusesFirstInvalidAndSendsNothing()
    {
        IRenderedComponent<VariantCreate> page = RenderVariantCreate();
        string skuReference = ElementReferenceId(page, "#variant-sku");
        page.Find("#variant-product").Change(s_productId.ToString());

        page.Find("form").Submit();

        string alert = page.Find("div[role='alert']").TextContent;
        Assert.Contains("SKU is required.", alert, StringComparison.Ordinal);
        Assert.Contains("Tracking mode is required.", alert, StringComparison.Ordinal);
        Assert.Contains("Unit of measure is required.", alert, StringComparison.Ordinal);
        Assert.Equal(skuReference, FocusedReferenceId());
        Assert.Empty(_api.VariantCreates);
    }

    [Fact]
    public async Task VariantCreate_WhileSaving_DisablesSubmitAndMarksFormBusyAsync()
    {
        var gate = new TaskCompletionSource<ApiResult<CreatedResource>>();
        _api.VariantCreateGate = gate;
        IRenderedComponent<VariantCreate> page = RenderVariantCreate();
        FillValidVariant(page);

        page.Find("form").Submit();

        Assert.Equal("true", page.Find("form").GetAttribute("aria-busy"));
        Assert.True(page.Find("button[type='submit']").HasAttribute("disabled"));

        gate.SetResult(ApiResult.Success(new CreatedResource { Id = s_createdId }));
        await page.WaitForAssertionAsync(
            () => Assert.EndsWith($"catalog/variants/{s_createdId}", _context.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task VariantCreate_ConnectivityLoss_KeepsValuesAndRetryReusesSameKeyAsync()
    {
        _api.VariantCreateResults.Enqueue(ApiResult.Failure<CreatedResource>(Error(ApiErrorKind.Connectivity)));
        _api.VariantCreateResults.Enqueue(ApiResult.Success(new CreatedResource { Id = s_createdId }));
        IRenderedComponent<VariantCreate> page = RenderVariantCreate();
        FillValidVariant(page);

        page.Find("form").Submit();

        Assert.Contains("nothing is queued", page.Markup, StringComparison.Ordinal);
        Assert.Equal("SKU-1", page.Find("#variant-sku").GetAttribute("value"));
        Assert.Equal("each", page.Find("#variant-unit").GetAttribute("value"));

        FindButton(page, "Try again", index: 0).Click();
        await page.WaitForAssertionAsync(
            () => Assert.EndsWith($"catalog/variants/{s_createdId}", _context.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

        Assert.Equal(["key-1", "key-1"], _api.VariantCreates.Select(call => call.Key));
    }

    [Fact]
    public void VariantCreate_ValidationRejected_KeepsEnteredValues()
    {
        _api.VariantCreateResults.Enqueue(ApiResult.Failure<CreatedResource>(Error(ApiErrorKind.Validation, detail: "Unit is not supported.")));
        IRenderedComponent<VariantCreate> page = RenderVariantCreate();
        FillValidVariant(page);

        page.Find("form").Submit();

        Assert.Contains("Unit is not supported.", page.Markup, StringComparison.Ordinal);
        Assert.Equal("SKU-1", page.Find("#variant-sku").GetAttribute("value"));
        Assert.Equal("each", page.Find("#variant-unit").GetAttribute("value"));
    }

    [Fact]
    public void VariantCreate_DuplicateSku_ShowsErrorBesideSkuFieldAndFocusesIt()
    {
        _api.VariantCreateResults.Enqueue(ApiResult.Failure<CreatedResource>(Error(ApiErrorKind.Conflict, "DuplicateSku")));
        IRenderedComponent<VariantCreate> page = RenderVariantCreate();
        string skuReference = ElementReferenceId(page, "#variant-sku");
        FillValidVariant(page);

        page.Find("form").Submit();

        IElement error = page.Find("#variant-sku-error");
        Assert.Contains("SKU is already used", error.TextContent, StringComparison.Ordinal);
        Assert.Equal("alert", error.GetAttribute("role"));
        Assert.Equal("variant-sku-error", page.Find("#variant-sku").GetAttribute("aria-describedby"));
        Assert.Equal("true", page.Find("#variant-sku").GetAttribute("aria-invalid"));
        Assert.Equal("SKU-1", page.Find("#variant-sku").GetAttribute("value"));
        Assert.Equal(skuReference, FocusedReferenceId());
    }

    // ---- PieceCreate ----

    [Fact]
    public void PieceCreate_Render_StatesPieceAndStoryAreDraftAndNotPublic()
    {
        IRenderedComponent<PieceCreate> page = RenderPieceCreate();

        Assert.Equal("A new piece and its story are created in Draft and are not public.", page.Find("#piece-create-draft-note").TextContent);
    }

    [Fact]
    public void PieceCreate_VariantSelector_RequestsSerializedAndListsOnlyActiveSerializedVariants()
    {
        IRenderedComponent<PieceCreate> page = RenderPieceCreate();

        string[] values = page.Find("#piece-variant").QuerySelectorAll("option").Select(option => option.GetAttribute("value")!).ToArray();

        Assert.Equal(["", s_serializedVariantId.ToString()], values);
        Assert.Equal("Serialized", _api.LastVariantListQuery?.TrackingMode);
    }

    [Fact]
    public void PieceCreate_PreselectedVariant_IsSelected()
    {
        NavigationManager navigation = _context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("variantId", s_serializedVariantId.ToString()));

        IRenderedComponent<PieceCreate> page = RenderPieceCreate();

        Assert.Equal(s_serializedVariantId.ToString(), page.Find("#piece-variant").GetAttribute("value"));
    }

    [Fact]
    public void PieceCreate_NoVariantChosen_ListsProblemFocusesVariantAndSendsNothing()
    {
        IRenderedComponent<PieceCreate> page = RenderPieceCreate();
        string variantReference = ElementReferenceId(page, "#piece-variant");

        page.Find("form").Submit();

        Assert.Contains("Variant is required.", page.Find("div[role='alert']").TextContent, StringComparison.Ordinal);
        Assert.Equal(variantReference, FocusedReferenceId());
        Assert.Empty(_api.PieceCreates);
    }

    [Fact]
    public async Task PieceCreate_WhileSaving_DisablesSubmitAndMarksFormBusyAsync()
    {
        var gate = new TaskCompletionSource<ApiResult<CreatedResource>>();
        _api.PieceCreateGate = gate;
        IRenderedComponent<PieceCreate> page = RenderPieceCreate();
        page.Find("#piece-variant").Change(s_serializedVariantId.ToString());

        page.Find("form").Submit();

        Assert.Equal("true", page.Find("form").GetAttribute("aria-busy"));
        Assert.True(page.Find("button[type='submit']").HasAttribute("disabled"));

        gate.SetResult(ApiResult.Success(new CreatedResource { Id = s_createdId }));
        await page.WaitForAssertionAsync(
            () => Assert.EndsWith($"catalog/pieces/{s_createdId}", _context.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task PieceCreate_ConnectivityLoss_KeepsValuesAndRetryReusesSameKeyAsync()
    {
        _api.PieceCreateResults.Enqueue(ApiResult.Failure<CreatedResource>(Error(ApiErrorKind.Connectivity)));
        _api.PieceCreateResults.Enqueue(ApiResult.Success(new CreatedResource { Id = s_createdId }));
        IRenderedComponent<PieceCreate> page = RenderPieceCreate();
        page.Find("#piece-variant").Change(s_serializedVariantId.ToString());
        page.Find("#piece-finish").Input("Oiled");

        page.Find("form").Submit();

        Assert.Contains("nothing is queued", page.Markup, StringComparison.Ordinal);
        Assert.Equal("Oiled", page.Find("#piece-finish").GetAttribute("value"));

        FindButton(page, "Try again", index: 0).Click();
        await page.WaitForAssertionAsync(
            () => Assert.EndsWith($"catalog/pieces/{s_createdId}", _context.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

        Assert.Equal(["key-1", "key-1"], _api.PieceCreates.Select(call => call.Key));
    }

    [Fact]
    public void PieceCreate_ValidationRejected_KeepsEnteredValues()
    {
        _api.PieceCreateResults.Enqueue(ApiResult.Failure<CreatedResource>(Error(ApiErrorKind.Validation, detail: "Finish is not allowed.")));
        IRenderedComponent<PieceCreate> page = RenderPieceCreate();
        page.Find("#piece-variant").Change(s_serializedVariantId.ToString());
        page.Find("#piece-finish").Input("Oiled");

        page.Find("form").Submit();

        Assert.Contains("Finish is not allowed.", page.Markup, StringComparison.Ordinal);
        Assert.Equal("Oiled", page.Find("#piece-finish").GetAttribute("value"));
    }

    [Fact]
    public void PieceCreate_DuplicatePieceCode_ShowsErrorBesidePieceCodeFieldAndFocusesIt()
    {
        _api.PieceCreateResults.Enqueue(ApiResult.Failure<CreatedResource>(Error(ApiErrorKind.Conflict, "DuplicatePieceCode")));
        IRenderedComponent<PieceCreate> page = RenderPieceCreate();
        string pieceCodeReference = ElementReferenceId(page, "#piece-code");
        page.Find("#piece-variant").Change(s_serializedVariantId.ToString());
        page.Find("#piece-code").Input("P-1");

        page.Find("form").Submit();

        IElement error = page.Find("#piece-code-error");
        Assert.Contains("piece code is already in use", error.TextContent, StringComparison.Ordinal);
        Assert.Contains("piece-code-error", page.Find("#piece-code").GetAttribute("aria-describedby"), StringComparison.Ordinal);
        Assert.Equal("P-1", page.Find("#piece-code").GetAttribute("value"));
        Assert.Equal(pieceCodeReference, FocusedReferenceId());
    }

    // ---- Availability ----

    [Theory]
    [InlineData(typeof(ProductCreate))]
    [InlineData(typeof(VariantCreate))]
    [InlineData(typeof(PieceCreate))]
    public void CreateForms_Pages_DoNotRestrictAccessBeyondSignedInStaffAndOwner(Type page)
    {
        // Role enforcement belongs to the API; a page-level role or policy would hide a form from one role.
        AuthorizeAttribute? authorize = page.GetCustomAttribute<AuthorizeAttribute>();

        Assert.True(authorize is null || (authorize.Roles is null && authorize.Policy is null));
        Assert.NotNull(page.GetCustomAttribute<RouteAttribute>());
    }

    [Theory]
    [InlineData("Staff")]
    [InlineData("Owner")]
    public void CreateForms_SignedInAsRole_RenderAllThreeForms(string role)
    {
        BunitAuthorizationContext authorization = _context.AddAuthorization();
        authorization.SetAuthorized("user");
        authorization.SetRoles(role);

        IRenderedComponent<ProductCreate> product = _context.Render<ProductCreate>();
        IRenderedComponent<VariantCreate> variant = RenderVariantCreate();
        IRenderedComponent<PieceCreate> piece = RenderPieceCreate();

        Assert.NotNull(product.Find("button[type='submit']"));
        Assert.NotNull(variant.Find("button[type='submit']"));
        Assert.NotNull(piece.Find("button[type='submit']"));
    }

    // ---- Helpers ----

    private static ApiError Error(ApiErrorKind kind, string? errorCode = null, string? detail = null) =>
        new(kind, null, errorCode, "title", detail, null);

    // bUnit writes an element's reference id only into the render that captured it, so read it right after the first render.
    private static string ElementReferenceId<TComponent>(IRenderedComponent<TComponent> page, string selector)
        where TComponent : IComponent
    {
        string? id = page.Find(selector).GetAttribute("blazor:elementReference");
        Assert.NotNull(id);
        Assert.NotEmpty(id);
        return id;
    }

    private static IElement FindButton<TComponent>(IRenderedComponent<TComponent> page, string label, int index)
        where TComponent : IComponent
    {
        return page.FindAll("button").Where(button => button.TextContent.Trim() == label).ElementAtOrDefault(index)
            ?? throw new ElementNotFoundException($"button '{label}'");
    }

    private static void FillValidVariant(IRenderedComponent<VariantCreate> page)
    {
        page.Find("#variant-product").Change(s_productId.ToString());
        page.Find("#variant-sku").Input("SKU-1");
        page.Find("#variant-tracking").Change("Quantity");
        page.Find("#variant-unit").Input("each");
    }

    private string FocusedReferenceId()
    {
        JSRuntimeInvocation invocation = _context.JSInterop.VerifyFocusAsyncInvoke();
        return Assert.IsType<ElementReference>(invocation.Arguments[0]).Id;
    }

    private IRenderedComponent<VariantCreate> RenderVariantCreate() => _context.Render<VariantCreate>();

    private IRenderedComponent<PieceCreate> RenderPieceCreate() => _context.Render<PieceCreate>();

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed record CreateCall<TRequest>(TRequest Request, string? Key);

    /// <summary>A scripted catalog client. Only the list and create calls the three create forms use are supported.</summary>
    private sealed class FakeCatalogApiClient : ICatalogApiClient
    {
        public Queue<ApiResult<CreatedResource>> ProductCreateResults { get; } = new();

        public Queue<ApiResult<CreatedResource>> VariantCreateResults { get; } = new();

        public Queue<ApiResult<CreatedResource>> PieceCreateResults { get; } = new();

        public TaskCompletionSource<ApiResult<CreatedResource>>? ProductCreateGate { get; set; }

        public TaskCompletionSource<ApiResult<CreatedResource>>? VariantCreateGate { get; set; }

        public TaskCompletionSource<ApiResult<CreatedResource>>? PieceCreateGate { get; set; }

        public List<CreateCall<CreateProductContract>> ProductCreates { get; } = [];

        public List<CreateCall<CreateVariantContract>> VariantCreates { get; } = [];

        public List<CreateCall<CreatePieceContract>> PieceCreates { get; } = [];

        public VariantListQuery? LastVariantListQuery { get; private set; }

        public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default)
        {
            ProductResponse[] items =
            [
                Product(s_productId, "Plank", isActive: true),
                Product(s_archivedProductId, "Old board", isActive: false),
            ];
            return Task.FromResult(ApiResult.Success(Page(items)));
        }

        public Task<ApiResult<PagedResponse<VariantResponse>>> ListVariantsAsync(VariantListQuery query, CancellationToken cancellationToken = default)
        {
            LastVariantListQuery = query;
            VariantResponse[] items =
            [
                Variant(s_serializedVariantId, "SER-1", "Serialized", isActive: true),
                Variant(s_inactiveVariantId, "SER-OLD", "Serialized", isActive: false),
                Variant(s_quantityVariantId, "QTY-1", "Quantity", isActive: true),
            ];
            return Task.FromResult(ApiResult.Success(Page(items)));
        }

        public Task<ApiResult<VariantResponse>> GetVariantAsync(Guid variantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Failure<VariantResponse>(Error(ApiErrorKind.NotFound)));

        public Task<ApiResult<CreatedResource>> CreateProductAsync(CreateProductContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            ProductCreates.Add(new CreateCall<CreateProductContract>(request, idempotencyKey));
            return ProductCreateGate?.Task ?? Task.FromResult(ProductCreateResults.Dequeue());
        }

        public Task<ApiResult<CreatedResource>> CreateVariantAsync(CreateVariantContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            VariantCreates.Add(new CreateCall<CreateVariantContract>(request, idempotencyKey));
            return VariantCreateGate?.Task ?? Task.FromResult(VariantCreateResults.Dequeue());
        }

        public Task<ApiResult<CreatedResource>> CreatePieceAsync(CreatePieceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default)
        {
            PieceCreates.Add(new CreateCall<CreatePieceContract>(request, idempotencyKey));
            return PieceCreateGate?.Task ?? Task.FromResult(PieceCreateResults.Dequeue());
        }

        public Task<ApiResult<ProductResponse>> GetProductAsync(Guid productId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> UpdateProductAsync(Guid productId, UpdateProductContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> UpdateVariantAsync(Guid variantId, UpdateVariantContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<PagedResponse<PieceResponse>>> ListPiecesAsync(PieceListQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<PieceResponse>> GetPieceAsync(Guid pieceId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        private static PagedResponse<T> Page<T>(IReadOnlyList<T> items) =>
            new() { Items = items, TotalCount = items.Count, PageNumber = 1, PageSize = 100 };

        private static ProductResponse Product(Guid id, string name, bool isActive) =>
            new()
            {
                ProductId = id,
                Name = name,
                PublicationState = "Draft",
                IsActive = isActive,
                ETag = "v1",
                CreatedAt = DateTimeOffset.UnixEpoch,
                UpdatedAt = DateTimeOffset.UnixEpoch,
            };

        private static VariantResponse Variant(Guid id, string sku, string trackingMode, bool isActive) =>
            new()
            {
                VariantId = id,
                ProductId = s_productId,
                Sku = sku,
                TrackingMode = trackingMode,
                UnitOfMeasure = "each",
                Currency = "USD",
                IsActive = isActive,
                ETag = "v1",
            };
    }
}
