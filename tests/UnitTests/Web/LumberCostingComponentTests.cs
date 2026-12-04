using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Administration;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Costing;

namespace PenguinPlank.UnitTests.Web;

public sealed class LumberCostingComponentTests : IDisposable
{
    private readonly BunitContext _context = new();
    private readonly CostingClient _costing = new();
    private readonly InventoryClient _inventory = new();
    private readonly FaireClient _faire = new();
    private readonly SettingsClient _settings = new();
    private readonly Guid _first = Guid.NewGuid();
    private readonly Guid _second = Guid.NewGuid();

    public LumberCostingComponentTests()
    {
        _context.Services.AddSingleton<ICatalogApiClient>(new CatalogClient([Variant(_first, "FIRST"), Variant(_second, "SECOND")]));
        _context.Services.AddSingleton<ICostingApiClient>(_costing);
        _context.Services.AddSingleton<IInventoryApiClient>(_inventory);
        _context.Services.AddSingleton<IFaireOrderApiClient>(_faire);
        _context.Services.AddSingleton<IBusinessSettingsApiClient>(_settings);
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
        Assert.Contains("FIRST", page.Find("#order-heading").ParentElement!.TextContent, StringComparison.Ordinal);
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
        page.Find("#recipe-form").Submit();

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
        Button(page, "Reconcile order").Click();

        LumberOrderContract order = Assert.Single(_costing.Orders);
        Assert.Equal(2, order.Items.Single(item => item.VariantId == _first).Quantity);
        Assert.Equal(1, order.Items.Single(item => item.VariantId == _second).Quantity);
        Assert.Contains("10.123456", page.Markup, StringComparison.Ordinal);
        Assert.Contains("30.37", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void NewRecipe_StartsWithOnePartNamedMainAndNoRemoveButton()
    {
        _costing.Reads.Enqueue(Failure<LumberRecipeResponse>(ApiErrorKind.NotFound));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);

        Assert.Equal("Main", page.Find("#part-0-name").GetAttribute("value"));
        Assert.Empty(page.FindAll("#part-1-name"));
        Assert.Empty(page.FindAll("button[aria-label='Remove part 1']"));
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
        Assert.NotEmpty(page.FindAll("button[aria-label='Remove part 1']"));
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

        page.Find("button[aria-label='Remove part 2']").Click();

        Assert.Empty(page.FindAll("#part-1-name"));
        Assert.Empty(page.FindAll("button[aria-label='Remove part 1']"));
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

        Assert.Contains("Enter", page.Find("#part-0-board-feet").TextContent, StringComparison.Ordinal);
        Assert.Contains("Enter", page.Find("#recipe-board-feet").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Reconcile_UsesAvailableStockAndEstimatesOnlyManufacturingShortfall()
    {
        _inventory.Available[_first] = 3;
        _inventory.Available[_second] = 1;
        _costing.Reads.Enqueue(Saved(_first));
        _costing.Reads.Enqueue(Saved(_second));
        _costing.Estimate = ApiResult.Success(new LumberEstimateResponse
        {
            Requirements = [new() { Wood = "MAPLE", PricePerBoardFoot = 10, BoardFeet = 2, Cost = 20 }],
        });
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);
        Button(page, "Add saved recipe to order").Click();
        Open(page, _second);
        Button(page, "Add saved recipe to order").Click();
        page.Find($"#quantity-{_first:N}").Change("5");
        page.Find($"#quantity-{_second:N}").Change("1");
        Button(page, "Reconcile order").Click();

        LumberOrderContract estimate = Assert.Single(_costing.Orders);
        LumberOrderLineContract shortfall = Assert.Single(estimate.Items);
        Assert.Equal(_first, shortfall.VariantId);
        Assert.Equal(2, shortfall.Quantity);
        string[] quantities = [.. page.Find("table[aria-label='Order stock reconciliation'] tbody tr")
            .QuerySelectorAll("td").Select(cell => cell.TextContent.Trim())];
        Assert.Equal(["5", "3", "2"], quantities);
        Assert.Contains("Estimated lumber required to manufacture the shortfall", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void FaireOrders_CombinesVariantsBeforeSubtractingAvailableStock()
    {
        _faire.Orders = [
            FaireOrder(_first, 2),
            FaireOrder(_first, 3),
        ];
        _inventory.Available[_first] = 4;
        _costing.Estimate = ApiResult.Success(new LumberEstimateResponse { Requirements = [] });
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Button(page, "Manage Faire orders").Click();
        page.FindAll("#faire-heading ~ fieldset input[type=checkbox]")[0].Change(true);
        page.FindAll("#faire-heading ~ fieldset input[type=checkbox]")[1].Change(true);
        Button(page, "Plan selected orders").Click();
        Button(page, "Reconcile order").Click();

        LumberOrderLineContract shortfall = Assert.Single(Assert.Single(_costing.Orders).Items);
        Assert.Equal(_first, shortfall.VariantId);
        Assert.Equal(1, shortfall.Quantity);
        Assert.Equal("5", page.Find($"#quantity-{_first:N}").GetAttribute("value"));
    }

    [Fact]
    public void FaireOrders_UnmatchedLine_BlocksPlanning()
    {
        _faire.Orders = [FaireOrder(null, 1)];
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Button(page, "Manage Faire orders").Click();
        page.Find("#faire-heading ~ fieldset input[type=checkbox]").Change(true);
        Button(page, "Plan selected orders").Click();

        Assert.Contains("Review and match every line", page.Markup, StringComparison.Ordinal);
        Assert.Empty(_costing.Orders);
    }

    [Fact]
    public void FaireOrders_MissingSku_CanBeExplicitlyMatched()
    {
        _faire.Orders = [FaireOrder(null, 1)];
        var line = _faire.Orders[0].Lines[0];
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Button(page, "Manage Faire orders").Click();
        Button(page, "Review match").Click();
        Assert.Null(_faire.MappedVariant);
        page.FindAll("button").First(button => button.TextContent.Trim() == "Select").Click();

        Assert.Equal(_first, _faire.MappedVariant);
        Assert.Equal(line.ETag, _faire.SubmittedETag);
        Assert.Contains("Catalog match: FIRST", page.Markup, StringComparison.Ordinal);
    }

    private static FaireOrderResponse FaireOrder(Guid? variantId, int quantity) =>
        new(Guid.NewGuid(), Guid.NewGuid().ToString("N"), new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 10),
            [new FaireOrderLineResponse(Guid.NewGuid(), null, "Board", quantity, 10, variantId, variantId is null ? null : "FIRST", "\"version\"")]);

    [Fact]
    public void Reconcile_FullyAvailableOrder_DoesNotRequestLumberEstimate()
    {
        _inventory.Available[_first] = 2;
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Open(page, _first);
        Button(page, "Add saved recipe to order").Click();
        Button(page, "Reconcile order").Click();

        Assert.Empty(_costing.Orders);
        Assert.Contains("No manufacturing is needed.", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_Initially_ShowsOnlyTheRecipesTab()
    {
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        Assert.Equal("true", page.Find("#costing-tab-recipes").GetAttribute("aria-selected"));
        Assert.Equal("false", page.Find("#costing-tab-wood").GetAttribute("aria-selected"));
        Assert.False(page.Find("#costing-pane-recipes").HasAttribute("hidden"));
        Assert.True(page.Find("#costing-pane-wood").HasAttribute("hidden"));
        Assert.True(page.Find("#costing-pane-order").HasAttribute("hidden"));
    }

    [Fact]
    public void SelectTab_WoodTypes_ShowsThatPaneAndHidesTheOthers()
    {
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();

        page.Find("#costing-tab-wood").Click();

        Assert.False(page.Find("#costing-pane-wood").HasAttribute("hidden"));
        Assert.True(page.Find("#costing-pane-recipes").HasAttribute("hidden"));
        Assert.Contains("active", page.Find("#costing-tab-wood").ClassList);
        Assert.Equal("true", page.Find("#costing-tab-wood").GetAttribute("aria-selected"));
    }

    [Fact]
    public void SelectTab_AfterAMessage_ClearsTheMessage()
    {
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        page.Find("#costing-tab-wood").Click();
        page.Find("#wood-new-name").Change("Walnut");
        page.Find("#wood-new-price").Change("12");
        page.Find("#wood-add-form").Submit();
        Assert.Contains("Wood type added.", page.Markup, StringComparison.Ordinal);

        page.Find("#costing-tab-order").Click();

        Assert.DoesNotContain("Wood type added.", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void AddToOrder_ShowsTheCountOnTheOrderTabAndConfirms()
    {
        _costing.Reads.Enqueue(Saved(_first));
        IRenderedComponent<LumberCosting> page = _context.Render<LumberCosting>();
        Open(page, _first);

        Button(page, "Add saved recipe to order").Click();

        Assert.Contains("(1)", page.Find("#costing-tab-order").TextContent, StringComparison.Ordinal);
        Assert.Contains("is in order planning", page.Markup, StringComparison.Ordinal);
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
        page.Find("#costing-variant").Change(id.ToString());
        Button(page, "Open recipe").Click();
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
        public Task<ApiResult<FaireImportResponse>> ImportAsync(byte[] pdf, string key) => throw new NotSupportedException();
        public Task<ApiResult> MapAsync(Guid lineId, Guid variantId, string eTag)
        {
            MappedVariant = variantId;
            SubmittedETag = eTag;
            Orders = [.. Orders.Select(order => order with { Lines = [.. order.Lines.Select(line =>
                line.Id == lineId ? line with { VariantId = variantId, VariantLabel = "FIRST" } : line)] })];
            return Task.FromResult(ApiResult.Success());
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
        public Task<ApiResult> UpdateRecipeAsync(Guid variantId, LumberRecipeContract recipe, string eTag, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ApiResult<LumberRecipeVariantsResponse>> ListVariantsWithRecipesAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new LumberRecipeVariantsResponse { VariantIds = [] }));

        public Task<ApiResult<LumberEstimateResponse>> EstimateAsync(LumberOrderContract order, CancellationToken cancellationToken = default)
        {
            Orders.Add(order);
            return Task.FromResult(Estimate!);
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

    private sealed class InventoryClient : IInventoryApiClient
    {
        public Dictionary<Guid, int> Available { get; } = [];

        public Task<ApiResult<AvailableStockResponse>> GetAvailableStockAsync(Guid variantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new AvailableStockResponse
            {
                VariantId = variantId,
                AvailableQuantity = Available.GetValueOrDefault(variantId),
            }));

        public Task<ApiResult<PagedResponse<InventoryBalanceResponse>>> ListBalancesAsync(InventoryBalanceQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<PagedResponse<InventoryMovementResponse>>> ListMovementsAsync(InventoryMovementQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<ItemLookupResponse>> LookupItemAsync(string code, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> ReceiveStockAsync(ReceiveStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> TransferStockAsync(TransferStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> AdjustStockAsync(AdjustStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> RecordDamageAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> RecordDonationAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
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
        public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
