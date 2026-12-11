using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Catalog;
using PenguinPlank.Web.Pages.Catalog;
using PenguinPlank.Web.Shell;
using static PenguinPlank.UnitTests.Web.ProductListTestData;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests for the Products page: the name link, the Status column, the variant and wood details, the
/// variant-read failure notice, live search, the Category filter, Include archived, Clear filters and grouping
/// (requirements 1 to 7).
/// </summary>
public sealed class ProductListComponentTests : IDisposable
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(5);
    private static readonly Guid s_cherry = Guid.Parse("00000000-0000-0000-0000-000000000031");

    private readonly BunitContext _context = new();
    private readonly ProductListCatalogClient _api = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));

    public ProductListComponentTests()
    {
        _context.Services.AddSingleton<ICatalogApiClient>(_api);
        _context.Services.AddSingleton<TimeProvider>(_clock);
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
        int productReads = _api.ProductReads;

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
        Assert.Equal(productReads, _api.ProductReads);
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
        Assert.Equal(2, _api.PagedQueries.Count);
        Assert.Single(_api.AllPagesQueries);
        Assert.Equal(1, _api.VariantReads);
        Assert.Equal(1, _api.SpeciesReads);
    }

    [Fact]
    public async Task ProductList_Typing_SearchesOnlyAfterTheDelayAsync()
    {
        ProductResponse walnut = Product("Walnut tray");
        ProductResponse cherry = Product("Cherry board");
        _api.Products.AddRange([walnut, cherry]);
        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        await page.Find("#product-search").InputAsync(new ChangeEventArgs { Value = "walnut" });
        _clock.Advance(ProductList.SearchDelay - TimeSpan.FromMilliseconds(1));

        Assert.Single(_api.PagedQueries);
        Assert.NotNull(page.Find($"#product-{cherry.ProductId}"));

        _clock.Advance(TimeSpan.FromMilliseconds(1));

        await page.WaitForAssertionAsync(() => Assert.Empty(page.FindAll($"#product-{cherry.ProductId}")), s_wait);
        Assert.Equal(2, _api.PagedQueries.Count);
        Assert.Equal("walnut", _api.PagedQueries[^1].Search);
        Assert.NotNull(page.Find($"#product-{walnut.ProductId}"));
    }

    [Fact]
    public async Task ProductList_Enter_SearchesAtOnceAndThePendingTimerDoesNotSearchAgainAsync()
    {
        ProductResponse walnut = Product("Walnut tray");
        ProductResponse cherry = Product("Cherry board");
        _api.Products.AddRange([walnut, cherry]);
        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        await page.Find("#product-search").InputAsync(new ChangeEventArgs { Value = "walnut" });
        await page.Find("form").SubmitAsync();

        await page.WaitForAssertionAsync(() => Assert.Empty(page.FindAll($"#product-{cherry.ProductId}")), s_wait);
        Assert.Equal(2, _api.PagedQueries.Count);
        Assert.Equal("walnut", _api.PagedQueries[^1].Search);

        _clock.Advance(ProductList.SearchDelay * 2);

        Assert.Equal(2, _api.PagedQueries.Count);
    }

    [Fact]
    public async Task ProductList_SearchForm_HasNoSearchButtonAsync()
    {
        _api.Products.Add(Product("Board"));

        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        IElement form = page.Find("form[role='search']");
        Assert.Empty(form.QuerySelectorAll("button"));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Search");
        Assert.Equal("Search products", page.Find("label[for='product-search']").TextContent.Trim());
    }

    [Fact]
    public async Task ProductList_CategoryOptions_ComeFromAllProductsWithUncategorizedLastAsync()
    {
        _api.Products.AddRange([Product("A", "trivets"), Product("B", " Boards "), Product("C"), Product("D", "boards"), Product("E", "Retired", isActive: false)]);

        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        Assert.Equal("Category", page.Find("label[for='product-category']").TextContent.Trim());
        Assert.Equal(["All categories", "Boards", "trivets", "Uncategorized"], OptionTexts(page));
        Assert.Equal(string.Empty, page.Find("#product-category option").GetAttribute("value"));
        ProductListQuery optionsRead = Assert.Single(_api.AllPagesQueries);
        Assert.Null(optionsRead.Search);
        Assert.Null(optionsRead.Category);
        Assert.False(optionsRead.IncludeArchived);
    }

    [Fact]
    public async Task ProductList_CategoryOptionsReadFails_ShowsOnlyAllCategoriesAsync()
    {
        _api.Products.AddRange([Product("A", "trivets"), Product("B")]);
        _api.FailProductsWhen = query => query.Paging.PageSize == PageCollector.PageSize;

        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        Assert.Equal(["All categories"], OptionTexts(page));
        Assert.Empty(page.FindAll(".alert-danger"));
    }

    [Fact]
    public async Task ProductList_NamedCategory_PassesTheCategoryToThePagedReadAsync()
    {
        ProductResponse board = Product("End-grain board", "Boards");
        ProductResponse trivet = Product("Trivet", "Trivets");
        _api.Products.AddRange([board, trivet]);
        IRenderedComponent<ProductList> page = await RenderLoadedAsync();

        page.Find("#product-category").Change("Boards");

        await page.WaitForAssertionAsync(() => Assert.Empty(page.FindAll($"#product-{trivet.ProductId}")), s_wait);
        Assert.Equal("Boards", _api.PagedQueries[^1].Category);
        Assert.NotNull(page.Find($"#product-{board.ProductId}"));
        Assert.NotNull(page.Find("nav[aria-label='Products pagination']"));
    }

    [Fact]
    public async Task ProductList_Uncategorized_ShowsOnlyBlankCategoryProductsFromAllPagesAndHidesThePagerAsync()
    {
        ProductResponse board = Product("Board", "Boards");
        _api.Products.Add(board);
        for (int i = 1; i <= 22; i++)
        {
            _api.Products.Add(Product($"Loose {i:D2}", category: i % 2 == 0 ? "  " : null));
        }

        IRenderedComponent<ProductList> page = await RenderLoadedAsync();
        page.Find("#product-category").Change(ProductCategoryOptions.Uncategorized);

        await page.WaitForAssertionAsync(() => Assert.Equal(22, page.FindAll("table[aria-label='Products'] tbody tr").Count), s_wait);
        Assert.Empty(page.FindAll($"#product-{board.ProductId}"));
        Assert.Empty(page.FindAll("nav[aria-label='Products pagination']"));
        Assert.Null(_api.AllPagesQueries[^1].Category);
    }

    [Fact]
    public async Task ProductList_IncludeArchived_ReloadsAtOnceAndRereadsTheCategoryOptionsAsync()
    {
        ProductResponse active = Product("Board", "Boards");
        ProductResponse archived = Product("Old knife", "Knives", isActive: false);
        _api.Products.AddRange([active, archived]);
        IRenderedComponent<ProductList> page = await RenderLoadedAsync();
        Assert.Empty(page.FindAll($"#product-{archived.ProductId}"));

        page.Find("#product-archived").Change(true);

        await page.WaitForAssertionAsync(() => Assert.NotNull(page.Find($"#product-{archived.ProductId}")), s_wait);
        Assert.True(_api.PagedQueries[^1].IncludeArchived);
        Assert.Equal(1, _api.PagedQueries[^1].Paging.Page);
        Assert.True(_api.AllPagesQueries[^1].IncludeArchived);
        Assert.Equal(["All categories", "Boards", "Knives"], OptionTexts(page));
    }

    [Fact]
    public async Task ProductList_ActiveFilter_ShowsTheSummaryAndClearFiltersResetsEverythingAsync()
    {
        ProductResponse board = Product("Board", "Boards");
        ProductResponse tray = Product("Tray", "Boards");
        ProductResponse trivet = Product("Trivet", "Trivets");
        _api.Products.AddRange([board, tray, trivet]);
        IRenderedComponent<ProductList> page = await RenderLoadedAsync();
        Assert.Empty(page.FindAll("#product-filter-summary"));
        Assert.Empty(page.FindAll("#product-clear"));

        page.Find("#product-category").Change("Boards");
        await page.WaitForAssertionAsync(() => Assert.Equal("Showing 2 of 3 products", page.Find("#product-filter-summary").TextContent.Trim()), s_wait);
        await page.Find("#product-search").InputAsync(new ChangeEventArgs { Value = "tray" });
        await page.Find("form").SubmitAsync();
        await page.WaitForAssertionAsync(() => Assert.Equal("Showing 1 of 3 products", page.Find("#product-filter-summary").TextContent.Trim()), s_wait);
        page.Find("#product-archived").Change(true);
        await page.WaitForAssertionAsync(() => Assert.True(_api.PagedQueries[^1].IncludeArchived), s_wait);

        await page.Find("#product-clear").ClickAsync();

        await page.WaitForAssertionAsync(() => Assert.Equal(3, page.FindAll("table[aria-label='Products'] tbody tr").Count), s_wait);
        ProductListQuery last = _api.PagedQueries[^1];
        Assert.Null(last.Search);
        Assert.Null(last.Category);
        Assert.False(last.IncludeArchived);
        Assert.Equal(string.Empty, page.Find("#product-search").GetAttribute("value") ?? string.Empty);
        Assert.Equal(string.Empty, page.Find("#product-category").GetAttribute("value") ?? string.Empty);
        Assert.False(page.Find("#product-archived").HasAttribute("checked"));
        Assert.Empty(page.FindAll("#product-filter-summary"));
        Assert.Empty(page.FindAll("#product-clear"));
    }

    [Fact]
    public async Task ProductList_Grouping_ShowsHeadersWithCountsInOrderAndHidesThePagerAsync()
    {
        ProductResponse trivet = Product("Trivet", "trivets");
        ProductResponse board = Product("Board", "Boards");
        ProductResponse tray = Product("Tray", "boards ");
        ProductResponse loose = Product("Gift card holder");
        _api.Products.AddRange([trivet, board, tray, loose]);
        IRenderedComponent<ProductList> page = await RenderLoadedAsync();
        IElement groupSwitch = page.Find("#product-group");
        Assert.Equal("switch", groupSwitch.GetAttribute("role"));
        Assert.False(groupSwitch.HasAttribute("checked"));
        Assert.Contains("touch-target-switch", groupSwitch.ParentElement!.ClassList);
        Assert.Equal("Group by category", page.Find("label[for='product-group']").TextContent.Trim());

        groupSwitch.Change(true);

        await page.WaitForAssertionAsync(() => Assert.Equal(3, GroupButtons(page).Count), s_wait);
        Assert.Equal(["Boards \u00B7 2 products", "trivets \u00B7 1 product", "Uncategorized \u00B7 1 product"], GroupNames(page));
        Assert.Equal(3, page.FindAll("table[aria-label='Products'] tbody").Count);
        Assert.Empty(page.FindAll("nav[aria-label='Products pagination']"));
        Assert.All(GroupButtons(page), button =>
        {
            Assert.Equal("true", button.GetAttribute("aria-expanded"));
            Assert.Equal(button.Closest("tbody")!.Id, button.GetAttribute("aria-controls"));
        });
    }

    [Fact]
    public async Task ProductList_GroupCollapse_HidesRowsAndStaysCollapsedAfterASearchAsync()
    {
        ProductResponse board = Product("Oak board", "Boards");
        ProductResponse trivet = Product("Oak trivet", "Trivets");
        _api.Products.AddRange([board, trivet, Product("Maple board", "Boards")]);
        IRenderedComponent<ProductList> page = await RenderLoadedAsync();
        page.Find("#product-group").Change(true);
        await page.WaitForAssertionAsync(() => Assert.Equal(2, GroupButtons(page).Count), s_wait);

        await GroupButtons(page)[0].ClickAsync();

        IElement header = GroupButtons(page)[0];
        Assert.Equal("false", header.GetAttribute("aria-expanded"));
        Assert.Equal("Boards \u00B7 2 products", GroupNames(page)[0]);
        Assert.Empty(page.FindAll($"#product-{board.ProductId}"));
        Assert.NotNull(page.Find($"#product-{trivet.ProductId}"));

        await page.Find("#product-search").InputAsync(new ChangeEventArgs { Value = "oak" });
        await page.Find("form").SubmitAsync();

        await page.WaitForAssertionAsync(() => Assert.Equal("Boards \u00B7 1 product", GroupNames(page)[0]), s_wait);
        Assert.Equal("oak", _api.AllPagesQueries[^1].Search);
        Assert.Equal("false", GroupButtons(page)[0].GetAttribute("aria-expanded"));
        Assert.Empty(page.FindAll($"#product-{board.ProductId}"));
        Assert.Equal("true", GroupButtons(page)[1].GetAttribute("aria-expanded"));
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

    private static string[] OptionTexts(IRenderedComponent<ProductList> page) =>
        [.. page.FindAll("#product-category option").Select(option => option.TextContent.Trim())];

    private static IReadOnlyList<IElement> GroupButtons(IRenderedComponent<ProductList> page) =>
        page.FindAll("tr.product-group button");

    private static string[] GroupNames(IRenderedComponent<ProductList> page) =>
        [.. page.FindAll("tr.product-group .product-group-name").Select(name => name.TextContent.Trim())];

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

        /// <summary>Gets or sets the product reads that fail.</summary>
        public Func<ProductListQuery, bool> FailProductsWhen { get; set; } = _ => false;

        public List<ProductListQuery> ProductQueries { get; } = [];

        public int ProductReads => ProductQueries.Count;

        /// <summary>Gets the reads of the paged table (20 per page).</summary>
        public List<ProductListQuery> PagedQueries =>
            [.. ProductQueries.Where(query => query.Paging.PageSize == CatalogListModel<ProductResponse>.DefaultPageSize)];

        /// <summary>Gets the all-pages reads (the category options read and the grouping or Uncategorized read).</summary>
        public List<ProductListQuery> AllPagesQueries =>
            [.. ProductQueries.Where(query => query.Paging.PageSize == PageCollector.PageSize)];

        public int VariantReads { get; private set; }

        public int SpeciesReads { get; private set; }

        // Mirrors the server filters: name search and category ignoring case; archived products only when asked.
        public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default)
        {
            ProductQueries.Add(query);
            if (FailProductsWhen(query))
            {
                return Task.FromResult(ApiResult.Failure<PagedResponse<ProductResponse>>(Error()));
            }

            List<ProductResponse> matching = [.. Products.Where(product =>
                (query.IncludeArchived || product.IsActive)
                && (query.Search is null || product.Name.Contains(query.Search, StringComparison.OrdinalIgnoreCase))
                && (query.Category is null || string.Equals(product.Category?.Trim(), query.Category, StringComparison.OrdinalIgnoreCase)))];
            return Task.FromResult(ApiResult.Success(Page(matching, query.Paging)));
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
