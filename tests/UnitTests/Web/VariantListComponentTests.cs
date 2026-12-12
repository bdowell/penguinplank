using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Catalog;
using PenguinPlank.Web.Pages.Catalog;
using PenguinPlank.Web.Shell;
using static PenguinPlank.UnitTests.Web.ProductListTestData;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for the Variants page rows: the SKU link, the Archived badge, the product and variant names with their
/// failure notice, the wood pills, the stock and price text and the Owner-only Recipe column (requirements 1, 2, 3 and 6).
/// </summary>
public sealed class VariantListComponentTests : IDisposable
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(5);
    private static readonly Guid s_cherry = Guid.Parse("00000000-0000-0000-0000-000000000031");

    private readonly BunitContext _context = new();
    private readonly VariantListCatalogFake _catalog = new();
    private readonly CountingCostingClient _costing = new();
    private readonly CountingStockClient _stock = new();

    public VariantListComponentTests()
    {
        _context.Services.AddSingleton<ICatalogApiClient>(_catalog);
        _context.Services.AddSingleton<ICostingApiClient>(_costing);
        _context.Services.AddSingleton<IFulfillmentApiClient>(_stock);
        _catalog.Species.Add(new WoodSpeciesNameResponse { Id = s_cherry, Name = "Cherry", IsArchived = false });
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task VariantList_Row_ShowsTheSkuAsALinkInTheRowHeaderWithNoEditButtonOrStatusColumnAsync()
    {
        ProductResponse board = AddProduct("Cutting board");
        VariantResponse variant = AddVariant(board, 85m, name: "Large");

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Staff");

        IElement header = page.Find($"#variant-{variant.VariantId}");
        Assert.Equal("TH", header.TagName);
        Assert.Equal("row", header.GetAttribute("scope"));
        IElement link = header.QuerySelector("a.variant-link")!;
        Assert.Equal($"catalog/variants/{variant.VariantId}", link.GetAttribute("href"));
        Assert.Equal(variant.Sku, link.TextContent.Trim());
        Assert.Empty(header.QuerySelectorAll(".badge"));
        Assert.DoesNotContain(page.FindAll("a, button"), element => element.TextContent.Trim() == "Edit");
        Assert.DoesNotContain(page.FindAll("a"), element => (element.GetAttribute("aria-label") ?? string.Empty).StartsWith("Edit variant", StringComparison.Ordinal));
        Assert.Equal(["SKU", "Product and variant", "In Shopify", "Retail price"], page.FindAll("thead th").Select(cell => cell.TextContent.Trim()));
        Assert.All(Row(page, variant).QuerySelectorAll("td"), cell => Assert.False(string.IsNullOrEmpty(cell.GetAttribute("data-label"))));
    }

    [Fact]
    public async Task VariantList_Intro_IsOneShortSentenceAndKeepsAddVariantAsync()
    {
        AddVariant(AddProduct("Board"), 45m);

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Staff");

        Assert.Contains("Each variant is one sellable size, wood or style, with its own SKU and price.", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("the same way Shopify counts it", page.Markup, StringComparison.Ordinal);
        IElement add = page.FindAll("a").Single(anchor => anchor.TextContent.Trim() == "Add variant");
        Assert.Equal("catalog/variants/new", add.GetAttribute("href"));
    }

    [Fact]
    public async Task VariantList_ArchivedVariant_ShowsTheArchivedBadgeAndMutesEveryCellAsync()
    {
        ProductResponse board = AddProduct("Cutting board");
        VariantResponse active = AddVariant(board, 85m, name: "Large");
        VariantResponse archived = AddVariant(board, 60m, name: "Small", isActive: false);
        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Owner");

        page.Find("#variant-archived").Change(true);
        await page.Find("form").SubmitAsync();
        await page.WaitForAssertionAsync(() => Assert.NotNull(page.Find($"#variant-{archived.VariantId}")), s_wait);

        IElement badge = Assert.Single(page.Find($"#variant-{archived.VariantId}").QuerySelectorAll(".badge"));
        Assert.Equal("Archived", badge.TextContent.Trim());
        Assert.Contains("text-bg-light", badge.ClassName, StringComparison.Ordinal);
        IElement archivedRow = Row(page, archived);
        Assert.All(archivedRow.QuerySelectorAll("th, td"), cell => Assert.Contains("text-body-secondary", cell.ClassList));
        Assert.Contains("text-body-secondary", archivedRow.QuerySelector("a.variant-link")!.ClassList);
        Assert.Equal(string.Empty, archivedRow.QuerySelector("td[data-label='Recipe']")!.TextContent.Trim());
        IElement activeRow = Row(page, active);
        Assert.Empty(activeRow.QuerySelectorAll(".badge"));
        Assert.All(activeRow.QuerySelectorAll("th, td[data-label='Product and variant']"), cell => Assert.DoesNotContain("text-body-secondary", cell.ClassList));
        Assert.DoesNotContain("Status", page.Find("thead").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task VariantList_ProductAndVariant_ShowsTheProductNameAndTheVariantNameOrAMutedDefaultAsync()
    {
        ProductResponse board = AddProduct("Cutting board");
        ProductResponse retired = AddProduct("Retired tray", isActive: false);
        VariantResponse named = AddVariant(board, 85m, name: " Large ");
        VariantResponse unnamed = AddVariant(retired, 40m);

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Staff");

        Assert.Equal(["Cutting board", "Large"], NameLines(page, named));
        Assert.Equal(["Retired tray", "Default"], NameLines(page, unnamed));
        IElement[] unnamedLines = [.. NameCell(page, unnamed).Children.Where(child => child.TagName == "DIV")];
        Assert.Contains("text-body-secondary", unnamedLines[1].ClassList);
        Assert.DoesNotContain("text-body-secondary", NameCell(page, named).Children[1].ClassList);
        Assert.DoesNotContain("None", page.Find("table").TextContent, StringComparison.Ordinal);
        Assert.True(Assert.Single(_catalog.ProductQueries).IncludeArchived);
    }

    [Fact]
    public async Task VariantList_WoodPills_UseTheCompositionOrTheVariantNameFallbackAsync()
    {
        ProductResponse board = AddProduct("Board");
        VariantResponse cherry = AddVariant(board, 85m, name: "Large", wood: [new WoodComponentContract { WoodSpeciesId = s_cherry }]);
        VariantResponse walnut = AddVariant(board, 60m, name: "Walnut Small");
        VariantResponse plain = AddVariant(board, 30m, name: "Small");

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Staff");

        Assert.Equal(["Cherry"], WoodTexts(page, cherry));
        Assert.Equal(["Walnut"], WoodTexts(page, walnut));
        Assert.Empty(WoodTexts(page, plain));
        Assert.Equal(1, _catalog.SpeciesReads);
    }

    [Fact]
    public async Task VariantList_InShopify_ShowsTheCountOutOfStockOrTheUnknownReasonAsync()
    {
        ProductResponse board = AddProduct("Board");
        VariantResponse stocked = AddVariant(board, 85m);
        VariantResponse empty = AddVariant(board, 85m);
        VariantResponse unknown = AddVariant(board, 85m);
        _stock.Counts[stocked.VariantId] = 12;
        _stock.Counts[empty.VariantId] = 0;

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Staff");

        IElement stockedCell = StockCell(page, stocked);
        Assert.Equal("12", stockedCell.QuerySelector("span")!.TextContent.Trim());
        Assert.Null(stockedCell.QuerySelector("div"));
        Assert.Contains("text-end", stockedCell.ClassList);
        Assert.Contains("tabular-nums", stockedCell.ClassList);

        IElement emptyCell = StockCell(page, empty);
        Assert.Equal("0", emptyCell.QuerySelector("span")!.TextContent.Trim());
        Assert.Contains("text-body-secondary", emptyCell.QuerySelector("span")!.ClassList);
        Assert.Equal(VariantStockText.OutOfStock, emptyCell.QuerySelector("div.small")!.TextContent.Trim());

        IElement unknownCell = StockCell(page, unknown);
        string reason = ShopifyStockText.Explanation(new FulfillmentStockItemResponse(unknown.VariantId, null, "NoInventoryRecord"))!;
        Assert.Equal(ShopifyStockText.Unknown, unknownCell.QuerySelector("span")!.TextContent.Trim());
        Assert.Equal(reason, unknownCell.QuerySelector("div.small")!.TextContent.Trim());
        Assert.Empty(page.FindAll("p[role='status']"));
    }

    [Fact]
    public async Task VariantList_StockReadFails_SaysSoOnceAndShowsUnknownWithoutAReasonAsync()
    {
        VariantResponse variant = AddVariant(AddProduct("Board"), 85m);
        _stock.Fail = true;

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Staff");

        Assert.Equal(ShopifyStockText.ReadFailedExplanation, page.Find("p[role='status']").TextContent.Trim());
        IElement cell = StockCell(page, variant);
        Assert.Equal(ShopifyStockText.Unknown, cell.QuerySelector("span")!.TextContent.Trim());
        Assert.Null(cell.QuerySelector("div"));
    }

    [Fact]
    public async Task VariantList_RetailPrice_UsesTheMoneyFormatOrAMutedNotSetAsync()
    {
        ProductResponse board = AddProduct("Board");
        VariantResponse whole = AddVariant(board, 85m);
        VariantResponse cents = AddVariant(board, 85.5m);
        VariantResponse canadian = AddVariant(board, 45m, currency: "CAD");
        VariantResponse unpriced = AddVariant(board, null);

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Staff");

        Assert.Equal("$85", PriceCell(page, whole).TextContent.Trim());
        Assert.Equal("$85.50", PriceCell(page, cents).TextContent.Trim());
        Assert.Equal("45 CAD", PriceCell(page, canadian).TextContent.Trim());
        IElement notSet = PriceCell(page, unpriced);
        Assert.Equal("Not set", notSet.TextContent.Trim());
        Assert.NotNull(notSet.QuerySelector("span.text-body-secondary"));
        Assert.Contains("tabular-nums", notSet.ClassList);
    }

    [Fact]
    public async Task VariantList_Owner_ShowsTheRecipeBadgeLinkOrAMutedAddRecipeLinkAndNothingForArchivedAsync()
    {
        ProductResponse board = AddProduct("Board");
        VariantResponse withRecipe = AddVariant(board, 85m);
        VariantResponse withoutRecipe = AddVariant(board, 60m);
        VariantResponse archived = AddVariant(board, 40m, isActive: false);
        _costing.Recipes.Add(withRecipe.VariantId);
        _catalog.ShowArchivedAlways = true;

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Owner");

        Assert.Equal("Recipe", page.FindAll("thead th")[^1].TextContent.Trim());
        IElement recipe = RecipeCell(page, withRecipe).QuerySelector("a")!;
        Assert.Equal($"workshop/recipes?variantId={withRecipe.VariantId}", recipe.GetAttribute("href"));
        Assert.Equal($"Edit recipe for variant {withRecipe.Sku}", recipe.GetAttribute("aria-label"));
        IElement badge = recipe.QuerySelector(".badge")!;
        Assert.Equal("Recipe", badge.TextContent.Trim());
        Assert.Contains("text-bg-success", badge.ClassName, StringComparison.Ordinal);

        IElement add = RecipeCell(page, withoutRecipe).QuerySelector("a.recipe-add")!;
        Assert.Equal("Add recipe", add.TextContent.Trim());
        Assert.Equal($"Add recipe for variant {withoutRecipe.Sku}", add.GetAttribute("aria-label"));
        Assert.Equal($"workshop/recipes?variantId={withoutRecipe.VariantId}", add.GetAttribute("href"));
        Assert.Contains("text-body-secondary", add.ClassList);
        Assert.Empty(add.QuerySelectorAll(".badge"));

        Assert.Empty(RecipeCell(page, archived).Children);
        Assert.DoesNotContain(page.FindAll("a.btn"), anchor => anchor.TextContent.Contains("recipe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task VariantList_OwnerRecipeLookupFails_KeepsTheColumnWithEmptyCellsAsync()
    {
        VariantResponse variant = AddVariant(AddProduct("Board"), 85m);
        _costing.LookupFails = true;

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Owner");

        Assert.Equal("Recipe", page.FindAll("thead th")[^1].TextContent.Trim());
        Assert.Empty(RecipeCell(page, variant).Children);
        Assert.Single(_costing.LookupCalls);
    }

    [Fact]
    public async Task VariantList_Staff_HasNoRecipeColumnNoLookupAndNoCostWordingAsync()
    {
        AddVariant(AddProduct("Board"), 85m);

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Staff");

        Assert.DoesNotContain(page.FindAll("thead th"), cell => cell.TextContent.Trim() == "Recipe");
        Assert.Empty(page.FindAll("td[data-label='Recipe']"));
        Assert.Empty(page.FindAll("a[aria-label*='recipe']"));
        Assert.Empty(_costing.LookupCalls);
        Assert.DoesNotContain("cost", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VariantList_PageChange_DoesNotReadProductNamesOrSpeciesAgainAsync()
    {
        ProductResponse board = AddProduct("Board");
        for (int i = 1; i <= 25; i++)
        {
            AddVariant(board, i);
        }

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Staff");
        await page.FindAll("button").Single(button => button.TextContent == "Next page").ClickAsync();

        await page.WaitForAssertionAsync(() => Assert.NotNull(page.Find($"#variant-{_catalog.Variants[20].VariantId}")), s_wait);
        Assert.Equal(2, _catalog.VariantQueries.Count);
        Assert.Equal("Board", NameLines(page, _catalog.Variants[20])[0]);
        Assert.Single(_catalog.ProductQueries);
        Assert.Equal(1, _catalog.SpeciesReads);
    }

    [Fact]
    public async Task VariantList_ProductNamesFail_ShowsTheVariantNameOnlyAndTryAgainRereadsProductNamesOnlyAsync()
    {
        ProductResponse board = AddProduct("Cutting board");
        VariantResponse variant = AddVariant(board, 85m, name: "Large");
        _catalog.FailProducts = true;

        IRenderedComponent<VariantList> page = await RenderLoadedAsync("Staff");

        IElement notice = page.Find(".alert-warning");
        Assert.Contains(VariantList.ProductNamesUnavailableMessage, notice.TextContent, StringComparison.Ordinal);
        Assert.Equal(["Large"], NameLines(page, variant));

        _catalog.FailProducts = false;
        await notice.QuerySelector("button")!.ClickAsync();

        await page.WaitForAssertionAsync(() => Assert.Equal(["Cutting board", "Large"], NameLines(page, variant)), s_wait);
        Assert.Empty(page.FindAll(".alert-warning"));
        Assert.Equal(2, _catalog.ProductQueries.Count);
        Assert.Single(_catalog.VariantQueries);
        Assert.Equal(1, _catalog.SpeciesReads);
        Assert.Single(_stock.Requests);
    }

    private ProductResponse AddProduct(string name, bool isActive = true)
    {
        ProductResponse product = Product(name, isActive: isActive);
        _catalog.Products.Add(product);
        return product;
    }

    private VariantResponse AddVariant(
        ProductResponse product,
        decimal? retailPrice,
        string currency = "USD",
        bool isActive = true,
        string? name = null,
        IReadOnlyList<WoodComponentContract>? wood = null)
    {
        VariantResponse variant = Variant(product.ProductId, retailPrice, currency, isActive, name, wood);
        _catalog.Variants.Add(variant);
        return variant;
    }

    private async Task<IRenderedComponent<VariantList>> RenderLoadedAsync(string role)
    {
        var session = new AuthSession(new FixedRoleAuthClient(role));
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);
        IRenderedComponent<VariantList> page = _context.Render<VariantList>();
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("table[aria-label='Variants'] tbody tr")), s_wait);
        return page;
    }

    private static IElement Row(IRenderedComponent<VariantList> page, VariantResponse variant) =>
        page.Find($"#variant-{variant.VariantId}").ParentElement!;

    private static IElement NameCell(IRenderedComponent<VariantList> page, VariantResponse variant) =>
        Row(page, variant).QuerySelector("td[data-label='Product and variant']")!;

    private static IElement StockCell(IRenderedComponent<VariantList> page, VariantResponse variant) =>
        Row(page, variant).QuerySelector("td[data-label='In Shopify']")!;

    private static IElement PriceCell(IRenderedComponent<VariantList> page, VariantResponse variant) =>
        Row(page, variant).QuerySelector("td[data-label='Retail price']")!;

    private static IElement RecipeCell(IRenderedComponent<VariantList> page, VariantResponse variant) =>
        Row(page, variant).QuerySelector("td[data-label='Recipe']")!;

    // The product and variant name lines, without the wood pills line.
    private static string[] NameLines(IRenderedComponent<VariantList> page, VariantResponse variant) =>
        [.. NameCell(page, variant).Children
            .Where(child => child.TagName == "DIV" && child.QuerySelector(".wood-badges") is null)
            .Select(child => child.TextContent.Trim())];

    private static string[] WoodTexts(IRenderedComponent<VariantList> page, VariantResponse variant) =>
        [.. NameCell(page, variant).QuerySelectorAll(".wood-badge").Select(badge => badge.TextContent.Trim())];

    private static ApiError Error() => new(ApiErrorKind.Connectivity, null, null, "title", null, null);

    private static PagedResponse<T> Page<T>(IReadOnlyList<T> items, PagingOptions paging)
    {
        int number = paging.Page ?? 1;
        int size = paging.PageSize ?? items.Count;
        return new PagedResponse<T>
        {
            Items = [.. items.Skip((number - 1) * size).Take(size)],
            TotalCount = items.Count,
            PageNumber = number,
            PageSize = size,
        };
    }

    /// <summary>A catalog client serving in-memory products, variants and species, counting each read.</summary>
    private sealed class VariantListCatalogFake : ICatalogApiClient
    {
        public List<ProductResponse> Products { get; } = [];

        public List<VariantResponse> Variants { get; } = [];

        public List<WoodSpeciesNameResponse> Species { get; } = [];

        public bool FailProducts { get; set; }

        /// <summary>Gets or sets a value indicating whether archived variants are served without Include archived.</summary>
        public bool ShowArchivedAlways { get; set; }

        public List<ProductListQuery> ProductQueries { get; } = [];

        public List<VariantListQuery> VariantQueries { get; } = [];

        public int SpeciesReads { get; private set; }

        public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default)
        {
            ProductQueries.Add(query);
            return Task.FromResult(FailProducts
                ? ApiResult.Failure<PagedResponse<ProductResponse>>(Error())
                : ApiResult.Success(Page(Products, query.Paging)));
        }

        // Mirrors the server: archived variants only when asked.
        public Task<ApiResult<PagedResponse<VariantResponse>>> ListVariantsAsync(VariantListQuery query, CancellationToken cancellationToken = default)
        {
            VariantQueries.Add(query);
            List<VariantResponse> matching = [.. Variants.Where(variant => ShowArchivedAlways || query.IncludeArchived || variant.IsActive)];
            return Task.FromResult(ApiResult.Success(Page(matching, query.Paging)));
        }

        public Task<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> ListWoodSpeciesAsync(CancellationToken cancellationToken = default)
        {
            SpeciesReads++;
            return Task.FromResult(ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>(Species));
        }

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

    /// <summary>A costing client whose only working call is the variants-with-recipes lookup, recording each request.</summary>
    private sealed class CountingCostingClient : ICostingApiClient
    {
        public HashSet<Guid> Recipes { get; } = [];

        public List<Guid[]> LookupCalls { get; } = [];

        public bool LookupFails { get; set; }

        public Task<ApiResult<LumberRecipeVariantsResponse>> ListVariantsWithRecipesAsync(
            IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default)
        {
            LookupCalls.Add([.. variantIds]);
            return Task.FromResult(LookupFails
                ? ApiResult.Failure<LumberRecipeVariantsResponse>(Error())
                : ApiResult.Success(new LumberRecipeVariantsResponse { VariantIds = [.. variantIds.Where(Recipes.Contains)] }));
        }

        public Task<ApiResult<LumberRecipeResponse>> GetRecipeAsync(Guid variantId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> CreateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string key, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> UpdateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string eTag, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<LumberEstimateResponse>> EstimateAsync(LumberOrderContract order, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<LumberPlanResponse>> PlanLumberAsync(LumberOrderContract order, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<WoodTypeListResponse>> ListWoodTypesAsync(bool includeArchived, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> CreateWoodTypeAsync(WoodTypeContract woodType, string key, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult> UpdateWoodTypeAsync(Guid id, WoodTypeContract woodType, string eTag, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>A Shopify stock client returning the count in <see cref="Counts"/> or NoInventoryRecord, recording each request.</summary>
    private sealed class CountingStockClient : IFulfillmentApiClient
    {
        public Dictionary<Guid, int> Counts { get; } = [];

        public bool Fail { get; set; }

        public List<Guid[]> Requests { get; } = [];

        public Task<ApiResult<FulfillmentStockResponse>> GetStockAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default)
        {
            Requests.Add([.. variantIds]);
            if (Fail)
            {
                return Task.FromResult(ApiResult.Failure<FulfillmentStockResponse>(Error()));
            }

            List<FulfillmentStockItemResponse> items =
            [
                .. variantIds.Select(id => Counts.TryGetValue(id, out int count)
                    ? new FulfillmentStockItemResponse(id, count)
                    : new FulfillmentStockItemResponse(id, null, "NoInventoryRecord")),
            ];
            return Task.FromResult(ApiResult.Success(new FulfillmentStockResponse([], items)));
        }
    }
}
