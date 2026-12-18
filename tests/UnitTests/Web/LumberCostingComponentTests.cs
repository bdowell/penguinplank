using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Administration;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Costing;

namespace PenguinPlank.UnitTests.Web;

public sealed partial class LumberCostingComponentTests : IDisposable
{
    private readonly BunitContext _context = new();
    private readonly CostingClient _costing = new();
    private readonly FaireClient _faire = new();
    private readonly FulfillmentClient _fulfillment = new();
    private readonly ConnectionsClient _connections = new();
    private readonly ImportClient _import = new();
    private readonly ShopifyInventoryClient _shopifyInventory = new();
    private readonly SettingsClient _settings = new();
    private readonly ProductionClient _production = new();
    private readonly FakeShopifyOrderClient _shopifyOrders = new();
    private readonly Guid _first = Guid.NewGuid();
    private readonly Guid _second = Guid.NewGuid();

    public LumberCostingComponentTests()
    {
        _context.Services.AddSingleton<ICatalogApiClient>(new CatalogClient([Variant(_first, "FIRST"), Variant(_second, "SECOND")]));
        _context.Services.AddSingleton<ICostingApiClient>(_costing);
        _context.Services.AddSingleton<IFulfillmentApiClient>(_fulfillment);
        _context.Services.AddSingleton<PenguinPlank.Web.Fulfillment.PlanningBasket>();
        _context.Services.AddSingleton<IIntegrationConnectionsApiClient>(_connections);
        _context.Services.AddSingleton<IImportApiClient>(_import);
        _context.Services.AddSingleton<IShopifyInventoryApiClient>(_shopifyInventory);
        _context.Services.AddSingleton<IFaireOrderApiClient>(_faire);
        _context.Services.AddSingleton<IBusinessSettingsApiClient>(_settings);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new Keys());
        _context.Services.AddSingleton<TimeProvider>(new PlanningClock());
        _context.Services.AddSingleton<IProductionApiClient>(_production);
        _context.Services.AddSingleton<IShopifyOrderApiClient>(_shopifyOrders);
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Save_NewRecipe_LoadsSavedVersionForOrder()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        page.Find("#part-0-length").Change("12");
        page.Find("#part-0-width").Change("12");
        page.Find("#part-0-thickness").Change("1");
        page.Find("#part-0-strip-0-wood").Change("Maple");
        page.Find("#part-0-strip-0-width").Change("12");
        page.Find("#part-0-strip-0-price").Change("10");
        page.Find("#recipe-form").Submit();

        Assert.Contains("Recipe saved.", page.Markup, StringComparison.Ordinal);
        Assert.Equal("Maple", Assert.Single(_costing.Created).Parts[0].Strips[0].Wood);
        Button(page, "Add saved recipe to order").Click();
        Assert.Contains("FIRST", Assert.Single(_context.Services.GetRequiredService<PenguinPlank.Web.Fulfillment.PlanningBasket>().Items).Label, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_ConfirmedButReloadFails_RequiresReopeningBeforeAnotherSave()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.Connectivity));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        page.Find("#part-0-length").Change("12");
        page.Find("#part-0-width").Change("12");
        page.Find("#part-0-thickness").Change("1");
        page.Find("#part-0-strip-0-wood").Change("Maple");
        page.Find("#part-0-strip-0-width").Change("12");
        page.Find("#part-0-strip-0-price").Change("10");
        page.Find("#recipe-form").Submit();

        Assert.Contains("Recipe saved, but could not be reloaded", page.Markup, StringComparison.Ordinal);
        Assert.True(Button(page, "Save recipe").HasAttribute("disabled"));
        Assert.Equal("Maple", Assert.Single(_costing.Created).Parts[0].Strips[0].Wood);
    }

    [Fact]
    public void Save_UnknownOutcome_RequiresReopeningAndDoesNotClaimSuccess()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        _costing.CreateResult = ApiResult.Failure(new ApiError(ApiErrorKind.Connectivity, null, null, "error", null, null));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        page.Find("#part-0-length").Change("12");
        page.Find("#part-0-width").Change("12");
        page.Find("#part-0-thickness").Change("1");
        page.Find("#part-0-strip-0-wood").Change("Maple");
        page.Find("#part-0-strip-0-width").Change("12");
        page.Find("#part-0-strip-0-price").Change("10");
        page.Find("#recipe-form").Submit();

        Assert.Contains("The save could not be confirmed", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Recipe saved.", page.Markup, StringComparison.Ordinal);
        Assert.True(Button(page, "Save recipe").HasAttribute("disabled"));
    }

    [Fact]
    public void NewRecipe_StartsWithOnePartNamedMainAndNoRemoveButton()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);

        Assert.Equal("Main", page.Find("#part-0-name").GetAttribute("value"));
        Assert.Empty(page.FindAll("#part-1-name"));
        Assert.Empty(page.FindAll("button[aria-label='Remove Main']"));
    }

    [Fact]
    public void RecipeWaste_DefaultAppliesToNewPartsButNotSavedParts()
    {
        _settings.Waste = 18.5m;
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);
        Assert.Equal("0", page.Find("#part-0-waste").GetAttribute("value"));
        Button(page, "Add part").Click();
        Assert.Equal("18.5", page.Find("#part-1-waste").GetAttribute("value"));

        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        Open(page, _second);
        Button(page, "Discard changes and switch").Click();
        Assert.Equal("18.5", page.Find("#part-0-waste").GetAttribute("value"));
    }

    [Fact]
    public void NewRecipe_SettingsUnavailable_DoesNotSilentlyUseZero()
    {
        _settings.Error = new ApiError(ApiErrorKind.Connectivity, null, null, "error", null, null);
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);

        Assert.Contains("Could not load the recipe waste default", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#part-0-waste"));
    }

    [Fact]
    public void AddPart_SecondPart_GetsAUniqueNameAndAnEmptyWoodGroup()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);

        Button(page, "Add part").Click();

        Assert.Equal("Part 2", page.Find("#part-1-name").GetAttribute("value"));
        Assert.NotNull(page.Find("#part-1-strip-0-wood"));
        Assert.NotEmpty(page.FindAll("button[aria-label='Remove Main']"));
    }

    [Fact]
    public void Save_TwoParts_SendsEachPartWithItsOwnGrainQuantityAndWood()
    {
        _costing.Woods.Add(Wood("Walnut", 20m, true));
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        FillPart(page, 0, "Catcher base", "Edge", "1", "Maple", "12");
        Button(page, "Add part").Click();
        FillPart(page, 1, "Cutting top", "End", "2", "Walnut", "12");

        page.Find("#recipe-form").Submit();

        LumberRecipeContract sent = Assert.Single(_costing.Created);
        Assert.Collection(
            sent.Parts,
            catcher =>
            {
                Assert.Equal("Catcher base", catcher.Name);
                Assert.Equal("Edge", catcher.Grain);
                Assert.Equal(1, catcher.Quantity);
                Assert.Equal("Maple", Assert.Single(catcher.Strips).Wood);
            },
            top =>
            {
                Assert.Equal("Cutting top", top.Name);
                Assert.Equal("End", top.Grain);
                Assert.Equal(2, top.Quantity);
                Assert.Equal("Walnut", Assert.Single(top.Strips).Wood);
            });
    }

    [Fact]
    public void RemovePart_SecondPart_LeavesTheFirstAndHidesTheRemoveButton()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);
        Button(page, "Add part").Click();

        page.Find("button[aria-label='Remove Part 2']").Click();

        Assert.Empty(page.FindAll("#part-1-name"));
        Assert.Empty(page.FindAll("button[aria-label='Remove Main']"));
    }

    [Fact]
    public void Open_SavedRecipeWithTwoParts_ShowsBothInOrder()
    {
        _costing.Reads.Enqueue(ApiResult.Success(new LumberRecipeResponse
        {
            VariantId = _first,
            ETag = "\"version\"",
            Recipe = new LumberRecipeContract { Parts = [PartContract("Base", "Edge", 1), PartContract("Top", "End", 2)] },
        }));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);

        Assert.Equal("Base", page.Find("#part-0-name").GetAttribute("value"));
        Assert.Equal("Top", page.Find("#part-1-name").GetAttribute("value"));
        Assert.Equal("2", page.Find("#part-1-quantity").GetAttribute("value"));
    }

    [Fact]
    public void BoardFeet_TwoParts_ShowsEachPartAndTheRecipeTotal()
    {
        _costing.Reads.Enqueue(ApiResult.Success(new LumberRecipeResponse
        {
            VariantId = _first,
            ETag = "\"version\"",
            Recipe = new LumberRecipeContract
            {
                Parts =
                [
                    PartContract("Base", "Edge", 1) with { LengthInches = 18, WidthInches = 12, ThicknessInches = 1 },
                    PartContract("Top", "End", 2) with { LengthInches = 18, WidthInches = 12, ThicknessInches = 0.75m },
                ],
            },
        }));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);

        Assert.Contains("1.500", page.Find("#part-0-board-feet").TextContent, StringComparison.Ordinal);
        Assert.Contains("2.250", page.Find("#part-1-board-feet").TextContent, StringComparison.Ordinal);
        Assert.Contains("3.750", page.Find("#recipe-board-feet").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void BoardFeet_IncompletePart_AsksForTheMissingInputInsteadOfAFigure()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);

        Assert.Contains("\u2014", page.Find("#part-0-board-feet").TextContent, StringComparison.Ordinal);
        Assert.Contains("Enter", page.Find("#recipe-board-feet").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_DefaultArea_ShowsTheRecipeEditorAndHidesWoodTypes()
    {
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Assert.False(page.Find("#costing-pane-recipes").HasAttribute("hidden"));
        Assert.True(page.Find("#costing-pane-wood").HasAttribute("hidden"));
        Assert.Equal("Recipes", page.Find("h1").TextContent.Trim());
        Assert.Empty(page.FindAll("#costing-tab-order"));
        Assert.Empty(page.FindAll("#costing-pane-order"));
    }

    [Fact]
    public void Render_WoodTypesArea_ShowsThatPaneAndHidesRecipes()
    {
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>(
            parameters => parameters.Add(p => p.Area, PenguinPlank.Web.Costing.CostingArea.WoodTypes));

        Assert.False(page.Find("#costing-pane-wood").HasAttribute("hidden"));
        Assert.True(page.Find("#costing-pane-recipes").HasAttribute("hidden"));
        Assert.Equal("Wood types", page.Find("h1").TextContent.Trim());
    }

    [Fact]
    public void AddToOrder_PutsTheVariantInThePlanningBasketAndLinksToOrderPlanning()
    {
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);

        Button(page, "Add saved recipe to order").Click();

        Assert.Equal(_first, Assert.Single(_context.Services.GetRequiredService<PenguinPlank.Web.Fulfillment.PlanningBasket>().Items).VariantId);
        Assert.Contains("is in order planning", page.Markup, StringComparison.Ordinal);
        Assert.Equal("order-planning", page.Find("#planning-link").GetAttribute("href"));
    }

    [Fact]
    public void Render_WoodTypes_ListsNamesAndPrices()
    {
        _costing.Woods.Add(Wood("Walnut", 14.5m, true));
        _costing.Woods.Add(Wood("Cherry", null, true));

        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        string table = page.Find("table[aria-label='Wood types']").TextContent;
        Assert.Contains("Maple", table, StringComparison.Ordinal);
        Assert.Contains("14.5", table, StringComparison.Ordinal);
        Assert.Contains("Not priced", table, StringComparison.Ordinal);
    }

    [Fact]
    public void AddWoodType_ValidInput_SendsTrimmedNameAndPrice()
    {
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        page.Find("#wood-new-name").Change("  Walnut ");
        page.Find("#wood-new-price").Change("12.5");
        page.Find("#wood-add-form").Submit();

        WoodTypeContract sent = Assert.Single(_costing.CreatedWoods);
        Assert.Equal("Walnut", sent.Name);
        Assert.Equal(12.5m, sent.PricePerBoardFoot);
        Assert.Contains("Wood type added.", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Walnut", page.Find("table[aria-label='Wood types']").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ChooseWoodType_InRecipe_FillsPriceFromList()
    {
        _costing.Woods.Add(Wood("Walnut", 14m, true));
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);

        page.Find("#part-0-strip-0-wood").Change("Walnut");

        Assert.Equal("14", page.Find("#part-0-strip-0-price").GetAttribute("value"));
    }

    [Fact]
    public void ChooseWoodType_InRecipe_OffersOnlyActiveWoodTypes()
    {
        _costing.Woods.Add(Wood("Oak", 8m, false));
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);

        string[] options = [.. page.FindAll("#part-0-strip-0-wood option").Select(option => option.GetAttribute("value") ?? string.Empty)];

        Assert.Contains("Maple", options);
        Assert.DoesNotContain("Oak", options);
    }

    [Fact]
    public void EditWoodType_NewPrice_SendsUpdateWithLastReadVersion()
    {
        WoodTypeResponse maple = _costing.Woods[0];
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        page.Find("button[aria-label='Edit Maple']").Click();
        page.Find("#wood-edit-price").Change("11");
        page.Find("#wood-edit-form").Submit();

        (Guid id, WoodTypeContract wood, string eTag) = Assert.Single(_costing.UpdatedWoods);
        Assert.Equal(maple.Id, id);
        Assert.Equal(11m, wood.PricePerBoardFoot);
        Assert.True(wood.IsActive);
        Assert.Equal(maple.ETag, eTag);
        Assert.Contains("Wood type saved.", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void EditWoodType_Unticked_ArchivesAndHidesItFromTheList()
    {
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        page.Find("button[aria-label='Edit Maple']").Click();
        page.Find("#wood-edit-active").Change(false);
        page.Find("#wood-edit-form").Submit();

        Assert.False(Assert.Single(_costing.UpdatedWoods).Wood.IsActive);
    }

    [Fact]
    public void ArchivedWoodTypes_AreHiddenUntilRequested()
    {
        _costing.Woods.Add(Wood("Oak", 8m, false));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Assert.DoesNotContain("Oak", page.Find("table[aria-label='Wood types']").TextContent, StringComparison.Ordinal);

        page.Find("#wood-show-archived").Change(true);

        string table = page.Find("table[aria-label='Wood types']").TextContent;
        Assert.Contains("Oak", table, StringComparison.Ordinal);
        Assert.Contains("Archived", table, StringComparison.Ordinal);
    }

    [Fact]
    public void EditWoodType_StaleVersion_ShowsErrorAndReloadsList()
    {
        _costing.UpdateWoodResult = ApiResult.Failure(new ApiError(ApiErrorKind.StaleVersion, null, null, "error", null, null));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        page.Find("button[aria-label='Edit Maple']").Click();
        page.Find("#wood-edit-form").Submit();

        Assert.NotEmpty(page.FindAll(".alert-danger"));
        Assert.Empty(page.FindAll("#wood-edit-form"));
    }

    private static void FillPart(
        IRenderedComponent<LumberCosting> page, int index, string name, string grain, string pieces, string wood, string width)
    {
        page.Find($"#part-{index}-name").Change(name);
        page.Find($"#part-{index}-grain").Change(grain);
        page.Find($"#part-{index}-quantity").Change(pieces);
        page.Find($"#part-{index}-length").Change("18");
        page.Find($"#part-{index}-width").Change(width);
        page.Find($"#part-{index}-thickness").Change("1");
        page.Find($"#part-{index}-strip-0-wood").Change(wood);
        page.Find($"#part-{index}-strip-0-width").Change(width);
        page.Find($"#part-{index}-strip-0-price").Change("10");
    }

    private static void Open(IRenderedComponent<LumberCosting> page, Guid id)
    {
        page.Find("#costing-variant-picker").Focus();
        page.Find($"#costing-variant-picker-option-{id:N}").Click();
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<LumberCosting> page, string text) =>
        page.FindAll("button").Single(button => button.TextContent.Trim() == text);

    private static WoodTypeResponse Wood(string name, decimal? price, bool active) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        PricePerBoardFoot = price,
        IsActive = active,
        ETag = "\"wood-version\"",
    };

    private static ApiResult<T> Failure<T>(ApiErrorKind kind) =>
        ApiResult.Failure<T>(new ApiError(kind, null, null, "error", null, null));

    private static ApiResult<LumberRecipeResponse> Saved(Guid variant) => ApiResult.Success(new LumberRecipeResponse
    {
        VariantId = variant,
        ETag = "\"version\"",
        Recipe = new LumberRecipeContract
        {
            Parts = [PartContract("Main", "Edge", 1)],
        },
    });

    private static LumberPartContract PartContract(string name, string grain, int quantity) => new()
    {
        Name = name,
        Quantity = quantity,
        Grain = grain,
        LengthInches = 12,
        WidthInches = 12,
        ThicknessInches = 1,
        Strips = [new() { Wood = "Maple", Count = 1, WidthInches = 12, PricePerBoardFoot = 10 }],
    };

    private static VariantResponse Variant(Guid id, string sku) => new()
    {
        VariantId = id,
        ProductId = Guid.NewGuid(),
        Sku = sku,
        TrackingMode = "Quantity",
        UnitOfMeasure = "each",
        Currency = "USD",
        IsActive = true,
        ETag = "\"variant\"",
    };

    private sealed class SettingsClient : IBusinessSettingsApiClient
    {
        public decimal Waste { get; set; }
        public ApiError? Error { get; set; }
        public Task<ApiResult<BusinessSettingsResponse>> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Error is not null ? ApiResult.Failure<BusinessSettingsResponse>(Error) : ApiResult.Success(new BusinessSettingsResponse
            {
                Timezone = "America/Los_Angeles",
                Currency = "USD",
                DefaultDimensionUnit = "in",
                DefaultLaborRate = 0,
                DefaultOverheadRate = 0,
                ImageSizeLimitBytes = 1,
                VideoSizeLimitBytes = 1,
                DefaultRecipeWastePercent = Waste,
                ETag = "\"version\"",
            }));
        public Task<ApiResult<BusinessSettingsResponse>> UpdateAsync(UpdateBusinessSettingsContract settings, string eTag, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FaireClient : IFaireOrderApiClient
    {
        public IReadOnlyList<FaireOrderResponse> Orders { get; set; } = [];
        public Guid? MappedVariant { get; private set; }
        public string? SubmittedETag { get; private set; }
        public Task<ApiResult<IReadOnlyList<FaireOrderResponse>>> ListAsync() => Task.FromResult(ApiResult.Success(Orders));
        public Task<ApiResult<FaireImportResponse>> ImportAsync(byte[] pdf, string key, bool replaceRetailerName = false) => throw new NotSupportedException();
        public List<(Guid OrderId, string? Name, string ETag)> RetailerChanges { get; } = [];
        public Task<ApiResult> SetRetailerNameAsync(Guid orderId, string? retailerName, string eTag)
        {
            RetailerChanges.Add((orderId, retailerName, eTag));
            return Task.FromResult(ApiResult.Success());
        }
        public List<Guid> VerifiedLines { get; } = [];
        public List<(Guid OrderId, string? Reference, string ETag)> Links { get; } = [];
        public List<(Guid OrderId, bool Shipped)> ShippedChanges { get; } = [];
        public Task<ApiResult> VerifyMatchAsync(Guid lineId, string eTag)
        {
            VerifiedLines.Add(lineId);
            Orders = [.. Orders.Select(order => order with { Lines = [.. order.Lines.Select(line => line.Id == lineId ? line with { MatchVerified = true } : line)] })];
            return Task.FromResult(ApiResult.Success());
        }
        public Task<ApiResult> LinkShopifyOrderAsync(Guid orderId, string? shopifyOrderReference, string eTag)
        {
            Links.Add((orderId, shopifyOrderReference, eTag));
            Orders = [.. Orders.Select(order => order.Id == orderId ? order with { ShopifyOrderReference = string.IsNullOrWhiteSpace(shopifyOrderReference) ? null : shopifyOrderReference.Trim() } : order)];
            return Task.FromResult(ApiResult.Success());
        }
        public Task<ApiResult> SetShippedAsync(Guid orderId, bool shipped, string eTag)
        {
            ShippedChanges.Add((orderId, shipped));
            Orders = [.. Orders.Select(order => order.Id == orderId ? order with { ShippedAtUtc = shipped ? DateTimeOffset.UnixEpoch : null } : order)];
            return Task.FromResult(ApiResult.Success());
        }
        public Task<ApiResult> MapAsync(Guid lineId, Guid variantId, string eTag)
        {
            MappedVariant = variantId;
            SubmittedETag = eTag;
            Orders = [.. Orders.Select(order => order with { Lines = [.. order.Lines.Select(line =>
                line.Id == lineId ? line with { VariantId = variantId, VariantLabel = "FIRST" } : line)] })];
            return Task.FromResult(ApiResult.Success());
        }

        public Task<ApiResult<FaireOrderRefreshResponse>> RefreshAsync()
        {
            throw new NotImplementedException();
        }

        public Task<ApiResult<FaireOrderSyncStatusResponse>> GetSyncStatusAsync()
        {
            throw new NotImplementedException();
        }

        public Task<ApiResult<OrderRemovalInfoResponse>> GetRemovalInfoAsync(Guid orderId)
        {
            throw new NotSupportedException();
        }

        public Task<ApiResult> RemoveOrderAsync(Guid orderId, string etag, bool exclude)
        {
            throw new NotSupportedException();
        }

        public Task<ApiResult> ExcludeOrderAsync(Guid orderId, string etag, string? reason, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<ApiResult> RestoreOrderAsync(Guid orderId, string etag, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class Keys : IIdempotencyKeyGenerator
    {
        public string NewKey() => Guid.NewGuid().ToString();
    }

    private sealed class CostingClient : ICostingApiClient
    {
        public Queue<ApiResult<LumberRecipeResponse>> Reads { get; } = new();
        public List<LumberRecipeContract> Created { get; } = [];
        public List<LumberRecipeContract> Updated { get; } = [];
        public List<Guid> RecipeVariants { get; } = [];
        public List<LumberOrderContract> Orders { get; } = [];
        public ApiResult CreateResult { get; set; } = ApiResult.Success();
        public ApiResult<LumberEstimateResponse>? Estimate { get; set; }
        public List<WoodTypeResponse> Woods { get; } = [Wood("Maple", 10m, true)];
        public List<WoodTypeContract> CreatedWoods { get; } = [];
        public List<(Guid Id, WoodTypeContract Wood, string ETag)> UpdatedWoods { get; } = [];
        public ApiResult UpdateWoodResult { get; set; } = ApiResult.Success();
        public Task<ApiResult<LumberRecipeResponse>> GetRecipeAsync(Guid variantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Reads.Dequeue());
        public Task<ApiResult> CreateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string key, CancellationToken cancellationToken = default)
        {
            Created.Add(recipe);
            return Task.FromResult(CreateResult);
        }
        public Task<ApiResult> UpdateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string eTag, CancellationToken cancellationToken = default)
        {
            Updated.Add(recipe);
            return Task.FromResult(ApiResult.Success());
        }

        public Task<ApiResult<LumberRecipeVariantsResponse>> ListVariantsWithRecipesAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new LumberRecipeVariantsResponse { VariantIds = [.. RecipeVariants] }));

        public Task<ApiResult<LumberEstimateResponse>> EstimateAsync(LumberOrderContract order, CancellationToken cancellationToken = default)
        {
            Orders.Add(order);
            return Task.FromResult(Estimate!);
        }

        public List<LumberOrderContract> PlanRequests { get; } = [];
        public LumberPlanResponse LumberPlan { get; set; } = new();
        public ApiError? LumberPlanError { get; set; }
        public Task<ApiResult<LumberPlanResponse>> PlanLumberAsync(LumberOrderContract order, CancellationToken cancellationToken = default)
        {
            PlanRequests.Add(order);
            return Task.FromResult(LumberPlanError is null ? ApiResult.Success(LumberPlan) : ApiResult.Failure<LumberPlanResponse>(LumberPlanError));
        }

        public Task<ApiResult<WoodTypeListResponse>> ListWoodTypesAsync(bool includeArchived, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new WoodTypeListResponse { Items = [.. Woods] }));

        public Task<ApiResult> CreateWoodTypeAsync(WoodTypeContract woodType, string key, CancellationToken cancellationToken = default)
        {
            CreatedWoods.Add(woodType);
            Woods.Add(Wood(woodType.Name, woodType.PricePerBoardFoot, true));
            return Task.FromResult(ApiResult.Success());
        }

        public Task<ApiResult> UpdateWoodTypeAsync(Guid id, WoodTypeContract woodType, string eTag, CancellationToken cancellationToken = default)
        {
            UpdatedWoods.Add((id, woodType, eTag));
            return Task.FromResult(UpdateWoodResult);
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
        public Task<ApiResult<VariantResponse>> GetVariantAsync(Guid variantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(variants.SingleOrDefault(variant => variant.VariantId == variantId) is { } found
                ? ApiResult.Success(found)
                : ApiResult.Failure<VariantResponse>(new ApiError(ApiErrorKind.NotFound, null, null, "error", null, null)));
        public Task<ApiResult<CreatedResource>> CreateVariantAsync(CreateVariantContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult> UpdateVariantAsync(Guid variantId, UpdateVariantContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<PagedResponse<PieceResponse>>> ListPiecesAsync(PieceListQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<PieceResponse>> GetPieceAsync(Guid pieceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<CreatedResource>> CreatePieceAsync(CreatePieceContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> ListWoodSpeciesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>([]));

        public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
