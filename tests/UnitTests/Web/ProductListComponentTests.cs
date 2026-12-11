using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Catalog;
using PenguinPlank.Web.Shell;
using static PenguinPlank.UnitTests.Web.ProductListTestData;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for the Products page rows: the name link, the Status column, the variant and wood details and the
/// variant-read failure notice (requirements 1, 2, 3, 4 and 7).
/// </summary>
public sealed class ProductListComponentTests : IDisposable
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(5);
    private static readonly Guid s_cherry = Guid.Parse("00000000-0000-0000-0000-000000000031");

    private readonly BunitContext _context = new();
    private readonly ProductListCatalogClient _api = new();

    public ProductListComponentTests()
    {
        _context.Services.AddSingleton<ICatalogApiClient>(_api);
        _context.Services.AddSingleton(new AuthSession(new FixedRoleAuthClient("Staff")));
        _api.Species.Add(new WoodSpeciesNameResponse { Id = s_cherry, Name = "Cherry", IsArchived = false });
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task ProductList_Row_ShowsTheNameAsALinkInTheRowHeaderAndNoEditButtonAsync()
    {
        ProductResponse board = Product("End-grain board", "Cutting boards");
        _api.Products.Add(board);

        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        IElement header = page.Find($"#product-{board.ProductId}");
        Assert.Equal("TH", header.TagName);
        Assert.Equal("row", header.GetAttribute("scope"));
        IElement link = header.QuerySelector("a.product-link")!;
        Assert.Equal($"catalog/products/{board.ProductId}", link.GetAttribute("href"));
        Assert.Equal("End-grain board", link.TextContent.Trim());
        Assert.DoesNotContain(page.FindAll("a, button"), element => element.TextContent.Trim() == "Edit");
        Assert.DoesNotContain(page.FindAll("a"), element => (element.GetAttribute("aria-label") ?? string.Empty).StartsWith("Edit product", StringComparison.Ordinal));
        Assert.Equal(["Name", "Category", "Variants", "Status"], page.FindAll("thead th").Select(cell => cell.TextContent.Trim()));
    }

    [Fact]
    public async Task ProductList_StatusColumn_ShowsDraftPublishedAndArchivedBadgesAndMutesArchivedRowsAsync()
    {
        ProductResponse draft = Product("Draft board");
        ProductResponse published = Product("Published tray", publicationState: "PublicApproved");
        ProductResponse archived = Product("Old knife", isActive: false);
        _api.Products.AddRange([draft, published, archived]);
        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        page.Find("#product-archived").Change(true);
        await page.Find("form").SubmitAsync();
        await page.WaitForAssertionAsync(() => Assert.NotNull(page.Find($"#product-{archived.ProductId}")), s_wait);

        Assert.Equal(["Draft"], BadgeTexts(page, draft));
        Assert.Equal(["Published"], BadgeTexts(page, published));
        Assert.Equal(["Draft", "Archived"], BadgeTexts(page, archived));
        Assert.Contains("text-bg-success", Row(page, published).QuerySelector(".badge")!.ClassName, StringComparison.Ordinal);
        IElement archivedRow = Row(page, archived);
        Assert.Contains("text-body-secondary", archivedRow.QuerySelector("a.product-link")!.ClassList);
        Assert.All(archivedRow.QuerySelectorAll("th, td"), cell => Assert.Contains("text-body-secondary", cell.ClassList));
        Assert.DoesNotContain("text-body-secondary", Row(page, draft).QuerySelector("a.product-link")!.ClassList);
    }

    [Fact]
    public async Task ProductList_BlankCategory_ShowsUncategorizedInMutedTextAsync()
    {
        ProductResponse holder = Product("Gift card holder", category: null);
        _api.Products.Add(holder);

        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        IElement category = Row(page, holder).QuerySelector("td[data-label='Category']")!;
        Assert.Equal("Uncategorized", category.TextContent.Trim());
        Assert.NotNull(category.QuerySelector("span.text-body-secondary"));
        Assert.DoesNotContain("None", page.Find("table").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProductList_SeededVariants_ShowsSummaryAndWoodPillsIncludingTheNameFallbackAsync()
    {
        ProductResponse cherry = Product("Cherry board");
        ProductResponse walnut = Product("Walnut tray");
        ProductResponse empty = Product("Coaster set");
        _api.Products.AddRange([cherry, walnut, empty]);
        WoodComponentContract[] cherryWood = [new WoodComponentContract { WoodSpeciesId = s_cherry }];
        _api.Variants.AddRange(
        [
            Variant(cherry.ProductId, 45m, wood: cherryWood),
            Variant(cherry.ProductId, 85m, wood: cherryWood),
            Variant(walnut.ProductId, 60m, name: "Walnut Large"),
        ]);

        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        Assert.Equal("2 variants \u00B7 $45\u2013$85", VariantsText(page, cherry));
        Assert.Equal("1 variant \u00B7 $60", VariantsText(page, walnut));
        Assert.Equal("No variants", VariantsText(page, empty));
        Assert.Contains("small", Row(page, cherry).QuerySelector("td[data-label='Variants']")!.ClassList);
        Assert.Equal(["Cherry"], WoodTexts(page, cherry));
        Assert.Equal(["Walnut"], WoodTexts(page, walnut));
        Assert.Empty(WoodTexts(page, empty));
    }

    [Fact]
    public async Task ProductList_IncludeArchived_RebuildsTheSummaryWithoutReadingVariantsAgainAsync()
    {
        ProductResponse board = Product("Board");
        _api.Products.Add(board);
        _api.Variants.AddRange([Variant(board.ProductId, 45m), Variant(board.ProductId, 120m, isActive: false)]);
        IRenderedComponent<ProductList> page = await RenderLoadedAsync();
        Assert.Equal("1 variant \u00B7 $45", VariantsText(page, board));

        page.Find("#product-archived").Change(true);
        await page.Find("form").SubmitAsync();

        await page.WaitForAssertionAsync(() => Assert.Equal("2 variants \u00B7 $45\u2013$120", VariantsText(page, board)), s_wait);
        Assert.Equal(1, _api.VariantReads);
    }

    [Fact]
    public async Task ProductList_VariantReadFails_ShowsTheNoticeAndRowsAndTryAgainReadsVariantsOnlyAsync()
    {
        ProductResponse board = Product("Cherry board");
        _api.Products.Add(board);
        _api.Variants.Add(Variant(board.ProductId, 45m, name: "Cherry Small"));
        _api.FailVariants = true;

        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        IElement notice = page.Find(".alert-warning");
        Assert.Contains("Variant details are unavailable right now.", notice.TextContent, StringComparison.Ordinal);
        Assert.Equal(string.Empty, VariantsText(page, board));
        Assert.Empty(WoodTexts(page, board));
        Assert.Equal("Cherry board", Row(page, board).QuerySelector("a.product-link")!.TextContent.Trim());

        _api.FailVariants = false;
        await notice.QuerySelector("button")!.ClickAsync();

        await page.WaitForAssertionAsync(() => Assert.Equal("1 variant \u00B7 $45", VariantsText(page, board)), s_wait);
        Assert.Empty(page.FindAll(".alert-warning"));
        Assert.Equal(["Cherry"], WoodTexts(page, board));
        Assert.Equal(2, _api.VariantReads);
        Assert.Equal(1, _api.ProductReads);
        Assert.Equal(1, _api.SpeciesReads);
    }

    [Fact]
    public async Task ProductList_SpeciesLookupFails_StillShowsTheNameFallbackPillsAsync()
    {
        ProductResponse board = Product("Maple board");
        _api.Products.Add(board);
        _api.Variants.Add(Variant(board.ProductId, 45m, name: "Maple Small", wood: [new WoodComponentContract { WoodSpeciesId = s_cherry }]));
        _api.FailSpecies = true;

        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        Assert.Equal(["Maple"], WoodTexts(page, board));
        Assert.Empty(page.FindAll(".alert"));
    }

    [Fact]
    public async Task ProductList_PageChange_DoesNotReadVariantsOrSpeciesAgainAsync()
    {
        for (int i = 1; i <= 25; i++)
        {
            _api.Products.Add(Product($"Product {i:D2}"));
        }

        IRenderedComponent<ProductList> page = await RenderLoadedAsync();
        await page.FindAll("button").Single(button => button.TextContent == "Next page").ClickAsync();

        await page.WaitForAssertionAsync(() => Assert.NotNull(page.Find($"#product-{_api.Products[20].ProductId}")), s_wait);
        Assert.Equal(2, _api.ProductReads);
        Assert.Equal(1, _api.VariantReads);
        Assert.Equal(1, _api.SpeciesReads);
    }

    [Fact]
    public void CatalogPage_Wrapper_IsNotCenteredInAContainer()
    {
        IRenderedComponent<CatalogPage> page = _context.Render<CatalogPage>(parameters => parameters.Add(component => component.Title, "Title"));

        IElement section = page.Find("section.catalog-page");
        Assert.DoesNotContain("container-xl", section.ClassList);
        Assert.Contains("px-2", section.ClassList);
    }

    private async Task<IRenderedComponent<ProductList>> RenderLoadedAsync()
    {
        IRenderedComponent<ProductList> page = _context.Render<ProductList>();
        await page.WaitForAssertionAsync(() => Assert.NotEmpty(page.FindAll("table[aria-label='Products'] tbody tr")), s_wait);
        return page;
    }

    private static IElement Row(IRenderedComponent<ProductList> page, ProductResponse product) =>
        page.Find($"#product-{product.ProductId}").ParentElement!;

    private static string[] BadgeTexts(IRenderedComponent<ProductList> page, ProductResponse product) =>
        [.. Row(page, product).QuerySelectorAll("td[data-label='Status'] .badge").Select(badge => badge.TextContent.Trim())];

    private static string[] WoodTexts(IRenderedComponent<ProductList> page, ProductResponse product) =>
        [.. Row(page, product).QuerySelectorAll("th .wood-badge").Select(badge => badge.TextContent.Trim())];

    private static string VariantsText(IRenderedComponent<ProductList> page, ProductResponse product) =>
        Row(page, product).QuerySelector("td[data-label='Variants']")!.TextContent.Trim();

    /// <summary>A catalog client serving in-memory products, variants and species, counting each list read.</summary>
    private sealed class ProductListCatalogClient : ICatalogApiClient
    {
        public List<ProductResponse> Products { get; } = [];

        public List<VariantResponse> Variants { get; } = [];

        public List<WoodSpeciesNameResponse> Species { get; } = [];

        public bool FailVariants { get; set; }

        public bool FailSpecies { get; set; }

        public int ProductReads { get; private set; }

        public int VariantReads { get; private set; }

        public int SpeciesReads { get; private set; }

        public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default)
        {
            ProductReads++;
            return Task.FromResult(ApiResult.Success(Page(Products.Where(product => query.IncludeArchived || product.IsActive).ToList(), query.Paging)));
        }

        public Task<ApiResult<PagedResponse<VariantResponse>>> ListVariantsAsync(VariantListQuery query, CancellationToken cancellationToken = default)
        {
            VariantReads++;
            return Task.FromResult(FailVariants
                ? ApiResult.Failure<PagedResponse<VariantResponse>>(Error())
                : ApiResult.Success(Page(Variants, query.Paging)));
        }

        public Task<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> ListWoodSpeciesAsync(CancellationToken cancellationToken = default)
        {
            SpeciesReads++;
            return Task.FromResult(FailSpecies
                ? ApiResult.Failure<IReadOnlyList<WoodSpeciesNameResponse>>(Error())
                : ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>(Species));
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
    }
}
