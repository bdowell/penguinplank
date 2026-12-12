using System.Globalization;
using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Catalog;
using PenguinPlank.Web.Pages.Stock;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Component tests of the Inventory page (requirements 1, 2, 3, 4 and 5.2): the view switch, the stock change panel, the
/// entry forms, the Owner-only adjustment, the balance rows with the Shopify count, the filters, the cost columns rule,
/// the movement rows, server error display, and key reuse on retry.
/// </summary>
public sealed class StockComponentTests : IDisposable
{
    private static readonly Guid s_variantId = Guid.Parse("22222222-2222-2222-2222-111111111111");
    private static readonly Guid s_productId = Guid.Parse("33333333-3333-3333-3333-111111111111");
    private static readonly Guid s_locationId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid s_movementId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid s_cherry = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private readonly BunitContext _context = new();
    private readonly FakeInventoryApiClient _inventory = new();
    private readonly FakeCatalogApiClient _catalog = new();
    private readonly FakeShopifyStockClient _stock = new();

    public StockComponentTests()
    {
        _context.Services.AddSingleton<IInventoryApiClient>(_inventory);
        _context.Services.AddSingleton<ICatalogApiClient>(_catalog);
        _context.Services.AddSingleton<IFulfillmentApiClient>(_stock);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
        _catalog.Products.Add(Product(s_productId, "Serving board"));
        _catalog.Variants.Add(Variant(s_variantId, s_productId, "SKU-1", "Plank"));
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Render_Heading_IsInventoryWithIntroAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        Assert.Equal("Inventory", page.Find("#stock-heading").TextContent.Trim());
        Assert.Equal("Record a stock change", page.Find("#stock-record").TextContent.Trim());
        Assert.Contains("btn-primary", page.Find("#stock-record").ClassList);
    }

    [Fact]
    public async Task Render_Staff_HidesAdjustAndEveryCostWordAsync()
    {
        _inventory.Balances.Add(Balance(s_variantId, 7, unitCost: 4.5m));

        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        page.Find("#stock-record").Click();

        Assert.Empty(page.FindAll("#stock-change-adjustment"));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Adjust");
        Assert.Contains("Serving board", page.Find($"#balance-{_inventory.Balances[0].BalanceId}").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("cost", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Render_Owner_ShowsAdjustAndCostAsync()
    {
        _inventory.Balances.Add(Balance(s_variantId, 7, unitCost: 4.5m));

        IRenderedComponent<StockPage> page = await RenderAsync("Owner");
        page.Find("#stock-record").Click();

        Assert.Equal("Adjust", page.Find("#stock-change-adjustment").TextContent.Trim());
        Assert.Contains("Unit cost", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Total cost", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Balances_OwnerWithoutPositiveCost_HidesCostColumnsAsync()
    {
        _inventory.Balances.Add(Balance(s_variantId, 7, unitCost: 0m));

        IRenderedComponent<StockPage> page = await RenderAsync("Owner");

        Assert.DoesNotContain("Unit cost", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_PageSection_IsLeftAlignedWithoutContainerAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        IElement section = page.Find("section.stock-page");
        Assert.DoesNotContain(section.ClassList, name => name.StartsWith("container", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ViewSwitch_DefaultsToBalancesAndSwitchesToMovementsAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        Assert.Equal("true", page.Find("#stock-view-balances").GetAttribute("aria-pressed"));
        Assert.Equal("false", page.Find("#stock-view-movements").GetAttribute("aria-pressed"));
        Assert.NotNull(page.Find("#balances-heading"));

        page.Find("#stock-view-movements").Click();

        Assert.Equal("false", page.Find("#stock-view-balances").GetAttribute("aria-pressed"));
        Assert.Equal("true", page.Find("#stock-view-movements").GetAttribute("aria-pressed"));
        Assert.Contains("btn-dark", page.Find("#stock-view-movements").ClassList);
        Assert.Empty(page.FindAll("#balances-heading"));
        Assert.NotNull(page.Find("#movements-heading"));
    }

    [Fact]
    public async Task Panel_OpenChooseTypeAndClose_ShowsHelpAndFormThenHidesAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        Assert.Empty(page.FindAll("#stock-change-panel"));

        page.Find("#stock-record").Click();
        Assert.Equal("true", page.Find("#stock-change-receipt").GetAttribute("aria-pressed"));
        Assert.Equal("Receive stock", page.Find("#entry-heading").TextContent.Trim());

        page.Find("#stock-change-damage").Click();
        Assert.Equal("true", page.Find("#stock-change-damage").GetAttribute("aria-pressed"));
        Assert.Equal("false", page.Find("#stock-change-receipt").GetAttribute("aria-pressed"));
        Assert.Contains("broken or unsellable", page.Find("#stock-change-help").TextContent, StringComparison.Ordinal);
        Assert.Equal("Record damaged stock", page.Find("#entry-heading").TextContent.Trim());

        page.Find("#stock-record-close").Click();
        Assert.Empty(page.FindAll("#stock-change-panel"));
        Assert.NotNull(page.Find("#balances-heading"));
    }

    [Fact]
    public async Task Panel_RecordedChange_KeepsSuccessAndReloadsBalancesAsync()
    {
        _inventory.Balances.Add(Balance(s_variantId, 7));
        _inventory.CommandResults.Enqueue(ApiResult.Success(new StockMovementCreatedResponse { MovementId = s_movementId }));
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        int readsBefore = _inventory.BalanceQueries.Count;
        OpenPanel(page, "Receive");
        FillBasics(page, quantity: "5");
        _inventory.Balances[0] = _inventory.Balances[0] with { Quantity = 12 };

        page.Find("form").Submit();

        Assert.True(_inventory.BalanceQueries.Count > readsBefore);
        Assert.NotNull(page.Find("#stock-change-panel"));
        Assert.Contains(s_movementId.ToString(), page.Markup, StringComparison.Ordinal);
        Assert.Equal("12", QuantityCell(page, _inventory.Balances[0]).TextContent.Trim());
    }

    [Fact]
    public async Task Panel_RecordedChangeOnMovements_ReloadsMovementsAsync()
    {
        _inventory.CommandResults.Enqueue(ApiResult.Success(new StockMovementCreatedResponse { MovementId = s_movementId }));
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        page.Find("#stock-view-movements").Click();
        int readsBefore = _inventory.MovementQueries.Count;
        OpenPanel(page, "Receive");
        FillBasics(page, quantity: "5");

        page.FindAll("form").Single(form => form.QuerySelector("#entry-variant") is not null).Submit();

        Assert.Equal(readsBefore + 1, _inventory.MovementQueries.Count);
        Assert.Equal(1, _inventory.MovementQueries[^1].Paging.Page);
    }

    [Fact]
    public async Task EntryForm_SuccessfulRecord_RaisesOnRecordedAsync()
    {
        await SignInAsync("Staff");
        _inventory.CommandResults.Enqueue(ApiResult.Success(new StockMovementCreatedResponse { MovementId = s_movementId }));
        int raised = 0;
        IRenderedComponent<StockEntryForm> form = _context.Render<StockEntryForm>(parameters => parameters
            .Add(p => p.Kind, PenguinPlank.Web.Stock.StockEntryKind.Receipt)
            .Add(p => p.Variants, _catalog.Variants)
            .Add(p => p.OnRecorded, () => raised++));

        form.Find("form").Submit();
        Assert.Equal(0, raised);
        form.Find("#entry-variant").Change(s_variantId.ToString());
        form.Find("#entry-quantity").Change("2");
        form.Find("form").Submit();

        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task Balances_Row_ShowsProductVariantSkuAndWoodAsync()
    {
        Guid unnamed = Guid.NewGuid();
        _catalog.Species.Add(new WoodSpeciesNameResponse { Id = s_cherry, Name = "Cherry", IsArchived = false });
        _catalog.Variants[0] = _catalog.Variants[0] with { WoodComposition = [new WoodComponentContract { WoodSpeciesId = s_cherry }] };
        _catalog.Variants.Add(Variant(unnamed, s_productId, "SKU-2", name: null));
        _inventory.Balances.Add(Balance(s_variantId, 7));
        _inventory.Balances.Add(Balance(unnamed, 3));

        IRenderedComponent<StockPage> page = await RenderAsync("Owner");

        IElement header = page.Find($"#balance-{_inventory.Balances[0].BalanceId}");
        Assert.Equal(
            ["Serving board", "Plank", "SKU-1"],
            header.Children.Where(child => child.QuerySelector(".wood-badges") is null).Select(child => child.TextContent.Trim()));
        Assert.Equal(["Cherry"], header.QuerySelectorAll(".wood-badge").Select(badge => badge.TextContent.Trim()));
        Assert.Contains("small", header.Children[2].ClassList);
        IElement defaultName = page.Find($"#balance-{_inventory.Balances[1].BalanceId}").Children[1];
        Assert.Equal(VariantNameText.DefaultName, defaultName.TextContent.Trim());
        Assert.Contains("text-body-secondary", defaultName.ClassList);
        Assert.Equal(
            ["Quantity", "In Shopify", string.Empty],
            page.Find("table[aria-label='Balances'] tbody tr").QuerySelectorAll("td").Select(cell => cell.GetAttribute("data-label")));
    }

    [Fact]
    public async Task Balances_HideZero_IsOnByDefaultAndCanBeTurnedOffAsync()
    {
        Guid empty = Guid.NewGuid();
        _catalog.Variants.Add(Variant(empty, s_productId, "SKU-0", "Empty"));
        _inventory.Balances.Add(Balance(s_variantId, 7));
        _inventory.Balances.Add(Balance(empty, 0));

        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        Assert.True(page.Find("#balance-hide-zero").HasAttribute("checked"));
        Assert.Empty(page.FindAll($"#balance-{_inventory.Balances[1].BalanceId}"));
        Assert.Equal("7 units across 1 item", page.Find("#balance-summary").TextContent.Trim());

        page.Find("#balance-hide-zero").Change(false);

        IElement zero = QuantityCell(page, _inventory.Balances[1]);
        Assert.Equal("0", zero.TextContent.Trim());
        Assert.Contains("text-body-secondary", zero.ClassList);
        Assert.Contains("tabular-nums", zero.ClassList);
        Assert.Equal("7 units across 2 items", page.Find("#balance-summary").TextContent.Trim());
    }

    [Fact]
    public async Task Balances_FilterBox_NarrowsAsTheUserTypesAsync()
    {
        Guid other = Guid.NewGuid();
        Guid otherProduct = Guid.NewGuid();
        _catalog.Products.Add(Product(otherProduct, "Cutting board"));
        _catalog.Variants.Add(Variant(other, otherProduct, "CUT-1", "Large"));
        _inventory.Balances.Add(Balance(s_variantId, 7));
        _inventory.Balances.Add(Balance(other, 2));

        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        page.Find("#balance-filter-text").Input("cutting");

        Assert.Single(page.FindAll("table[aria-label='Balances'] tbody tr"));
        Assert.NotNull(page.Find($"#balance-{_inventory.Balances[1].BalanceId}"));
        Assert.Empty(page.FindAll("button[type='submit']"));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Apply filters");
    }

    [Fact]
    public async Task Balances_ShopifyColumn_ShowsCountsAndDifferenceBadgeWithTintAsync()
    {
        Guid matching = Guid.NewGuid();
        Guid unknown = Guid.NewGuid();
        _catalog.Variants.Add(Variant(matching, s_productId, "SKU-M", "Matching"));
        _catalog.Variants.Add(Variant(unknown, s_productId, "SKU-U", "Unknown count"));
        _inventory.Balances.Add(Balance(s_variantId, 7));
        _inventory.Balances.Add(Balance(matching, 4));
        _inventory.Balances.Add(Balance(unknown, 2));
        _stock.Counts[s_variantId] = 5;
        _stock.Counts[matching] = 4;

        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        IElement differs = Row(page, _inventory.Balances[0]);
        Assert.Contains("table-warning", differs.ClassList);
        Assert.Equal("5", ShopifyCell(differs).QuerySelector("span")?.TextContent.Trim());
        IElement badge = differs.QuerySelector(".badge")!;
        Assert.Equal("Differs by 2", badge.TextContent.Trim());
        Assert.Contains("text-bg-warning", badge.ClassList);

        IElement same = Row(page, _inventory.Balances[1]);
        Assert.DoesNotContain("table-warning", same.ClassList);
        Assert.Null(same.QuerySelector(".badge"));
        Assert.Equal("4", ShopifyCell(same).QuerySelector("span")?.TextContent.Trim());

        IElement notKnown = Row(page, _inventory.Balances[2]);
        Assert.Null(notKnown.QuerySelector(".badge"));
        Assert.StartsWith(ShopifyStockText.Unknown, ShopifyCell(notKnown).TextContent.Trim(), StringComparison.Ordinal);
        Assert.NotNull(ShopifyCell(notKnown).QuerySelector("div.small"));
        Assert.DoesNotContain(ShopifyStockText.ReadFailedExplanation, page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Balances_ShopifyReadFails_ExplainsOnceAndShowsNoBadgesAsync()
    {
        Guid other = Guid.NewGuid();
        _catalog.Variants.Add(Variant(other, s_productId, "SKU-2", "Other"));
        _inventory.Balances.Add(Balance(s_variantId, 7));
        _inventory.Balances.Add(Balance(other, 3));
        _stock.Fail = true;

        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        Assert.Single(page.FindAll("p"), paragraph => paragraph.TextContent.Trim() == ShopifyStockText.ReadFailedExplanation);
        Assert.Empty(page.FindAll("table .badge"));
        Assert.Equal(ShopifyStockText.Unknown, ShopifyCell(Row(page, _inventory.Balances[0])).TextContent.Trim());
    }

    [Fact]
    public async Task Balances_OnlyDifferences_ShowsOnlyRowsWithABadgeAsync()
    {
        Guid matching = Guid.NewGuid();
        _catalog.Variants.Add(Variant(matching, s_productId, "SKU-M", "Matching"));
        _inventory.Balances.Add(Balance(s_variantId, 7));
        _inventory.Balances.Add(Balance(matching, 4));
        _stock.Counts[s_variantId] = 5;
        _stock.Counts[matching] = 4;

        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        Assert.False(page.Find("#balance-only-differences").HasAttribute("checked"));
        Assert.Equal(2, page.FindAll("table[aria-label='Balances'] tbody tr").Count);

        page.Find("#balance-only-differences").Change(true);

        IElement row = Assert.Single(page.FindAll("table[aria-label='Balances'] tbody tr"));
        Assert.Equal($"balance-{_inventory.Balances[0].BalanceId}", row.QuerySelector("th")?.Id);
    }

    [Fact]
    public async Task Balances_NarrowLayout_RendersCardsWithAccessibleLabelsAsync()
    {
        _inventory.Balances.Add(Balance(s_variantId, 7, unitCost: 4.5m));
        _stock.Counts[s_variantId] = 7;

        IRenderedComponent<StockPage> page = await RenderAsync("Owner");

        // The stacking table becomes one card per balance at narrow widths (CSS-switched); each card is headed by its
        // item and every value carries the label shown in place of the column header. An empty difference has no label.
        IElement table = page.Find("table[aria-label='Balances']");
        Assert.Contains("table-stack", table.ClassList);
        IElement row = Assert.Single(table.QuerySelectorAll("tbody tr"));
        Assert.Equal(
            ["Quantity", "In Shopify", string.Empty, "Unit cost", "Total cost"],
            row.QuerySelectorAll("td").Select(cell => cell.GetAttribute("data-label")));
    }

    [Fact]
    public async Task Balances_Initial_ReadsAllPagesForTheWorkshopOnlyAsync()
    {
        for (int index = 0; index < 205; index++)
        {
            _inventory.Balances.Add(Balance(s_variantId, 1));
        }

        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        Assert.All(_inventory.BalanceQueries, query => Assert.Equal(s_locationId, query.LocationId));
        Assert.Equal([1, 2], _inventory.BalanceQueries.Select(query => query.Paging.Page));
        Assert.Equal(205, page.FindAll("table[aria-label='Balances'] tbody tr").Count);
        Assert.Empty(page.FindAll("#balance-filter-location"));
        Assert.Empty(page.FindAll("#balance-filter-variant"));
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Next page");
    }

    [Fact]
    public async Task Render_VariantsBeyondTwoHundred_AreReadByPagingAsync()
    {
        _catalog.Variants.Clear();
        for (int index = 0; index < 250; index++)
        {
            _catalog.Variants.Add(Variant(Guid.NewGuid(), s_productId, $"SKU-{index:000}", $"Size {index}"));
        }

        VariantResponse last = _catalog.Variants[249];
        _inventory.Balances.Add(Balance(last.VariantId, 3));

        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        Assert.Equal([1, 2], _catalog.VariantQueries.Select(query => query.Paging.Page));
        Assert.All(_catalog.VariantQueries, query => Assert.True(query.IncludeArchived));
        Assert.True(_catalog.ProductQueries.All(query => query.IncludeArchived));
        IElement header = page.Find($"#balance-{_inventory.Balances[0].BalanceId}");
        Assert.Contains("SKU-249", header.TextContent, StringComparison.Ordinal);
        Assert.Contains("Serving board", header.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_VariantsReadFails_ShowsBannerAndTryAgainReadsBothListsAsync()
    {
        _catalog.FailVariants = true;
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        Assert.Contains("Variants could not be loaded.", page.Markup, StringComparison.Ordinal);
        int productReads = _catalog.ProductQueries.Count;

        _catalog.FailVariants = false;
        page.FindAll("button").First(button => button.TextContent.Trim() == "Try again").Click();

        Assert.DoesNotContain("Variants could not be loaded.", page.Markup, StringComparison.Ordinal);
        Assert.True(_catalog.ProductQueries.Count > productReads);
    }

    [Fact]
    public async Task Balances_ReadFails_ShowsBannerAndTryAgainReadsAgainAsync()
    {
        _inventory.Balances.Add(Balance(s_variantId, 7));
        _inventory.BalanceFailures.Enqueue(Error(ApiErrorKind.Server));

        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        Assert.Empty(page.FindAll("table[aria-label='Balances']"));

        page.FindAll("button").First(button => button.TextContent.Trim() == "Try again").Click();

        Assert.NotNull(page.Find($"#balance-{_inventory.Balances[0].BalanceId}"));
    }

    [Fact]
    public async Task Movements_ApplyFilters_SendsTypeAndDateRangeAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        page.Find("#stock-view-movements").Click();

        page.Find("#movement-filter-type").Change("Transfer");
        page.Find("#movement-filter-from").Change("2026-03-01");
        page.Find("#movement-filter-to").Change("2026-03-31");
        page.Find("form[role='search']").Submit();

        InventoryMovementQuery query = _inventory.MovementQueries[^1];
        Assert.Equal("Transfer", query.MovementType);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), query.FromDate);
        Assert.Equal(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero), query.ToDate);
    }

    [Fact]
    public async Task Movements_InvalidDateRange_ListsProblemAndSendsNoQueryAsync()
    {
        IRenderedComponent<StockPage> page = await RenderMovementsAsync("Staff");
        int readsBefore = _inventory.MovementQueries.Count;

        page.Find("#movement-filter-from").Change("2026-03-31");
        page.Find("#movement-filter-to").Change("2026-03-01");
        page.Find("form[role='search']").Submit();

        Assert.Contains("The to date must not be before the from date.", page.Find("div.alert-danger[role='alert']").TextContent, StringComparison.Ordinal);
        Assert.Equal(readsBefore, _inventory.MovementQueries.Count);
    }

    [Theory]
    [InlineData("Receipt", "text-bg-success")]
    [InlineData("Sale", "text-bg-info")]
    [InlineData("Damage", "text-bg-warning")]
    [InlineData("Correction", "text-bg-light")]
    public async Task Movements_Row_ShowsTypeAsStatusBadgeAsync(string type, string badgeClass)
    {
        InventoryMovementResponse movement = Movement(type, null, s_locationId, Line(s_variantId, 1));
        _inventory.Movements.Add(movement);

        IRenderedComponent<StockPage> page = await RenderMovementsAsync("Staff");

        IElement badge = page.Find($"#movement-{movement.MovementId} .badge");
        Assert.Equal(type, badge.TextContent.Trim());
        Assert.Contains(badgeClass, badge.ClassList);
    }

    [Fact]
    public async Task Movements_Lines_ShowSignedQuantitiesWithHiddenWordsAsync()
    {
        _inventory.Movements.Add(Movement("Receipt", null, s_locationId, Line(s_variantId, 3)));
        _inventory.Movements.Add(Movement("Damage", s_locationId, null, Line(s_variantId, 2)));
        _inventory.Movements.Add(Movement("Correction", s_locationId, null, Line(s_variantId, 4)));

        IRenderedComponent<StockPage> page = await RenderMovementsAsync("Staff");

        Assert.Equal(
            [("+3", "text-success", "added 3"), ("\u22122", "text-danger", "removed 2"), ("\u22124", "text-danger", "removed 4")],
            _inventory.Movements.Select(movement => SignedLine(page, movement)));
        IElement sign = page.Find($"#movement-{_inventory.Movements[1].MovementId}").ParentElement!.QuerySelector("span.tabular-nums")!;
        Assert.Equal("true", sign.GetAttribute("aria-hidden"));
    }

    [Fact]
    public async Task Movements_Lines_NameProductAndVariantWithFallbackAsync()
    {
        Guid unknown = Guid.NewGuid();
        _inventory.Movements.Add(Movement("Receipt", null, s_locationId, Line(s_variantId, 1), Line(unknown, 2)));

        IRenderedComponent<StockPage> page = await RenderMovementsAsync("Staff");

        IReadOnlyList<IElement> lines = [.. page.Find($"#movement-{_inventory.Movements[0].MovementId}").ParentElement!.QuerySelectorAll("li")];
        IElement[] known = [.. lines[0].Children.Take(3)];
        Assert.Equal(["Serving board", "Plank", "SKU-1"], known.Select(child => child.TextContent.Trim()));
        Assert.Contains("small", known[2].ClassList);
        Assert.Equal(unknown.ToString(), lines[1].Children[0].TextContent.Trim());
        Assert.Equal("+2", lines[1].QuerySelector("span.tabular-nums")?.TextContent.Trim());
    }

    [Fact]
    public async Task Movements_Date_IsShownInTheBusinessTimeZoneAsync()
    {
        InventoryMovementResponse movement = Movement("Receipt", null, s_locationId, Line(s_variantId, 1)) with
        {
            MovementDate = new DateTimeOffset(2026, 12, 12, 22, 44, 0, TimeSpan.Zero),
        };
        _inventory.Movements.Add(movement);
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

            IRenderedComponent<StockPage> page = await RenderMovementsAsync("Staff");

            IElement date = page.Find($"#movement-{movement.MovementId}").ParentElement!.QuerySelector("td[data-label='Date'] time")!;
            Assert.Equal("Sat 12 Dec 2026, 14:44", date.TextContent.Trim());
            Assert.Equal("2026-12-12T22:44:00.0000000+00:00", date.GetAttribute("datetime"));
            Assert.DoesNotContain("UTC", page.Markup, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task Movements_Owner_ShowsCarriedCostAsync()
    {
        _inventory.Movements.Add(Movement("Receipt", null, s_locationId, Line(s_variantId, 1, carriedCost: 4.5m)));

        IRenderedComponent<StockPage> page = await RenderMovementsAsync("Owner");

        Assert.Contains("cost ", page.Find("table[aria-label='Movements'] li").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Movements_Staff_HasNoCostInTheMarkupAsync()
    {
        // The server omits the cost for Staff; the view must not show it even if one arrives.
        _inventory.Movements.Add(Movement("Receipt", null, s_locationId, Line(s_variantId, 1, carriedCost: 4.5m)));

        IRenderedComponent<StockPage> page = await RenderMovementsAsync("Staff");

        Assert.NotNull(page.Find("table[aria-label='Movements'] li"));
        Assert.DoesNotContain("cost", page.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Receipt_ValidEntry_SendsContractAndShowsSuccessAfterConfirmationAsync()
    {
        _inventory.CommandResults.Enqueue(ApiResult.Success(new StockMovementCreatedResponse { MovementId = s_movementId }));
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        OpenPanel(page, "Receive");

        FillBasics(page, quantity: "5");
        page.Find("form").Submit();

        CommandCall call = Assert.Single(_inventory.Commands);
        Assert.Equal("Receipt", call.Kind);
        var contract = Assert.IsType<ReceiveStockContract>(call.Request);
        Assert.Equal(s_locationId, contract.LocationId);
        Assert.Equal(5, Assert.Single(contract.Lines).Quantity);
        Assert.Equal("key-1", call.Key);
        Assert.Contains(s_movementId.ToString(), page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Receipt_InvalidEntry_ListsProblemsAndSendsNothingAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        OpenPanel(page, "Receive");

        page.Find("form").Submit();

        Assert.Contains("Choose a variant.", page.Find("div.alert-danger[role='alert']").TextContent, StringComparison.Ordinal);
        Assert.Empty(_inventory.Commands);
    }

    [Fact]
    public async Task Receipt_ConnectivityLoss_KeepsValuesAndRetryReusesKeyAsync()
    {
        _inventory.CommandResults.Enqueue(ApiResult.Failure<StockMovementCreatedResponse>(Error(ApiErrorKind.Connectivity)));
        _inventory.CommandResults.Enqueue(ApiResult.Success(new StockMovementCreatedResponse { MovementId = s_movementId }));
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        OpenPanel(page, "Receive");
        FillBasics(page, quantity: "5");

        page.Find("form").Submit();
        Assert.Contains("nothing is queued", page.Markup, StringComparison.Ordinal);
        Assert.Equal("5", page.Find("#entry-quantity").GetAttribute("value"));
        page.Find("#stock-change-panel").QuerySelectorAll("button").First(button => button.TextContent.Trim() == "Try again").Click();

        Assert.Equal(["key-1", "key-1"], _inventory.Commands.Select(call => call.Key));
        Assert.Contains(s_movementId.ToString(), page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Receipt_ServerRejection_ShowsProblemDetailsAndKeepsValuesAsync()
    {
        var error = new ApiError(ApiErrorKind.Validation, 422, "LocationNotFound", "Unknown location", "Location does not exist.", "ref-9");
        _inventory.CommandResults.Enqueue(ApiResult.Failure<StockMovementCreatedResponse>(error));
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        OpenPanel(page, "Receive");
        FillBasics(page, quantity: "5");

        page.Find("form").Submit();

        string alert = page.Find("#stock-change-panel div.alert-danger").TextContent;
        Assert.Contains("Unknown location: Location does not exist.", alert, StringComparison.Ordinal);
        Assert.Contains("ref-9", alert, StringComparison.Ordinal);
        Assert.Equal("5", page.Find("#entry-quantity").GetAttribute("value"));
    }

    [Fact]
    public async Task Render_Entry_OffersNoTransferAndAsksForNoLocationAsync()
    {
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");

        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Transfer");
        OpenPanel(page, "Receive");
        Assert.DoesNotContain(page.FindAll("button"), button => button.TextContent.Trim() == "Transfer");
        Assert.Empty(page.FindAll("#entry-location"));
        Assert.Empty(page.FindAll("#entry-destination"));
    }

    [Theory]
    [InlineData("Damage", "Damage")]
    [InlineData("Donation", "Donation")]
    public async Task Removal_ValidEntry_SendsMovementTypeAsync(string button, string movementType)
    {
        _inventory.CommandResults.Enqueue(ApiResult.Success(new StockMovementCreatedResponse { MovementId = s_movementId }));
        IRenderedComponent<StockPage> page = await RenderAsync("Staff");
        OpenPanel(page, button);
        FillBasics(page, quantity: "1");

        page.Find("form").Submit();

        var contract = Assert.IsType<DamageOrDonationContract>(Assert.Single(_inventory.Commands).Request);
        Assert.Equal(movementType, contract.MovementType);
    }

    [Fact]
    public async Task Adjustment_Owner_RequiresReasonAndSendsSignedQuantityAsync()
    {
        _inventory.CommandResults.Enqueue(ApiResult.Success(new StockMovementCreatedResponse { MovementId = s_movementId }));
        IRenderedComponent<StockPage> page = await RenderAsync("Owner");
        OpenPanel(page, "Adjust");
        FillBasics(page, quantity: null);
        page.Find("#entry-signed-quantity").Change("-2");

        page.Find("form").Submit();
        Assert.Contains("A reason is required for an adjustment.", page.Markup, StringComparison.Ordinal);
        Assert.Empty(_inventory.Commands);

        page.Find("#entry-reason").Input("Recount");
        page.Find("form").Submit();

        var contract = Assert.IsType<AdjustStockContract>(Assert.Single(_inventory.Commands).Request);
        Assert.Equal(-2, contract.SignedQuantity);
        Assert.Equal("Recount", contract.Reason);
    }

    [Fact]
    public async Task Render_StaffAdjustmentForm_RendersNothingAsync()
    {
        await SignInAsync("Staff");

        IRenderedComponent<StockEntryForm> form = _context.Render<StockEntryForm>(parameters => parameters
            .Add(p => p.Kind, PenguinPlank.Web.Stock.StockEntryKind.Adjustment)
            .Add(p => p.Variants, []));

        Assert.Empty(form.FindAll("form"));
    }

    private async Task<IRenderedComponent<StockPage>> RenderAsync(string role)
    {
        await SignInAsync(role);
        return _context.Render<StockPage>();
    }

    private async Task SignInAsync(string role)
    {
        var auth = new FakeAuthApiClient(role);
        var session = new AuthSession(auth);
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);
    }

    private async Task<IRenderedComponent<StockPage>> RenderMovementsAsync(string role)
    {
        IRenderedComponent<StockPage> page = await RenderAsync(role);
        page.Find("#stock-view-movements").Click();
        return page;
    }

    private static (string Text, string Tone, string Words) SignedLine(IRenderedComponent<StockPage> page, InventoryMovementResponse movement)
    {
        IElement line = page.Find($"#movement-{movement.MovementId}").ParentElement!.QuerySelector("li")!;
        IElement sign = line.QuerySelector("span.tabular-nums")!;
        string tone = sign.ClassList.Single(name => name is "text-success" or "text-danger" or "text-body-secondary");
        return (sign.TextContent.Trim(), tone, line.QuerySelector("span.visually-hidden")!.TextContent.Trim());
    }

    private static InventoryMovementResponse Movement(string type, Guid? sourceId, Guid? destinationId, params InventoryMovementLineResponse[] lines) => new()
    {
        MovementId = Guid.NewGuid(),
        MovementType = type,
        MovementDate = new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero),
        SourceLocationId = sourceId,
        DestinationLocationId = destinationId,
        Lines = lines,
    };

    private static InventoryMovementLineResponse Line(Guid variantId, int quantity, decimal? carriedCost = null) => new()
    {
        LineId = Guid.NewGuid(),
        VariantId = variantId,
        Quantity = quantity,
        CarriedCost = carriedCost,
    };

    private static void OpenPanel(IRenderedComponent<StockPage> page, string type)
    {
        page.Find("#stock-record").Click();
        page.Find("#stock-change-panel").QuerySelectorAll("button").First(button => button.TextContent.Trim() == type).Click();
    }

    private static void FillBasics(IRenderedComponent<StockPage> page, string? quantity)
    {
        page.Find("#entry-variant").Change(s_variantId.ToString());
        if (quantity is not null)
        {
            page.Find("#entry-quantity").Change(quantity);
        }
    }

    private static IElement Row(IRenderedComponent<StockPage> page, InventoryBalanceResponse balance) =>
        page.Find($"#balance-{balance.BalanceId}").ParentElement!;

    private static IElement QuantityCell(IRenderedComponent<StockPage> page, InventoryBalanceResponse balance) =>
        Row(page, balance).QuerySelector("td[data-label='Quantity']")!;

    private static IElement ShopifyCell(IElement row) => row.QuerySelector("td[data-label='In Shopify']")!;

    private static ApiError Error(ApiErrorKind kind) => new(kind, null, null, "title", null, null);

    private static InventoryBalanceResponse Balance(Guid variantId, int quantity, decimal? unitCost = null) => new()
    {
        BalanceId = Guid.NewGuid(),
        VariantId = variantId,
        LocationId = s_locationId,
        Quantity = quantity,
        UnitCost = unitCost,
        TotalCost = unitCost * quantity,
        ETag = "v1",
    };

    private static VariantResponse Variant(Guid variantId, Guid productId, string sku, string? name) => new()
    {
        VariantId = variantId,
        ProductId = productId,
        Sku = sku,
        Name = name,
        TrackingMode = "Quantity",
        UnitOfMeasure = "each",
        Currency = "USD",
        IsActive = true,
        ETag = "v1",
    };

    private static ProductResponse Product(Guid productId, string name) => new()
    {
        ProductId = productId,
        Name = name,
        PublicationState = "Draft",
        IsActive = true,
        ETag = "v1",
        CreatedAt = DateTimeOffset.UnixEpoch,
        UpdatedAt = DateTimeOffset.UnixEpoch,
    };

    private static ApiResult<PagedResponse<T>> PageOf<T>(IReadOnlyList<T> items, PagingOptions paging)
    {
        int page = paging.Page ?? 1;
        int size = paging.PageSize ?? 20;
        return ApiResult.Success(new PagedResponse<T>
        {
            Items = [.. items.Skip((page - 1) * size).Take(size)],
            TotalCount = items.Count,
            PageNumber = page,
            PageSize = size,
        });
    }

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed record CommandCall(string Kind, object Request, string? Key);

    private sealed class FakeAuthApiClient(string role) : IAuthApiClient
    {
        public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "a@b.test", Role = role }));
    }

    private sealed class FakeInventoryApiClient : IInventoryApiClient
    {
        public List<InventoryBalanceResponse> Balances { get; } = [];

        public Queue<ApiError> BalanceFailures { get; } = new();

        public Queue<ApiResult<StockMovementCreatedResponse>> CommandResults { get; } = new();

        public List<InventoryBalanceQuery> BalanceQueries { get; } = [];

        public List<InventoryMovementQuery> MovementQueries { get; } = [];

        public List<InventoryMovementResponse> Movements { get; } = [];

        public List<CommandCall> Commands { get; } = [];

        public Task<ApiResult<PagedResponse<InventoryBalanceResponse>>> ListBalancesAsync(InventoryBalanceQuery query, CancellationToken cancellationToken = default)
        {
            BalanceQueries.Add(query);
            return Task.FromResult(BalanceFailures.Count > 0
                ? ApiResult.Failure<PagedResponse<InventoryBalanceResponse>>(BalanceFailures.Dequeue())
                : PageOf(Balances, query.Paging));
        }

        public Task<ApiResult<AvailableStockResponse>> GetAvailableStockAsync(Guid variantId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<WorkshopLocationResponse>> GetWorkshopLocationAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new WorkshopLocationResponse { LocationId = s_locationId }));

        public Task<ApiResult<PagedResponse<InventoryMovementResponse>>> ListMovementsAsync(InventoryMovementQuery query, CancellationToken cancellationToken = default)
        {
            MovementQueries.Add(query);
            return Task.FromResult(PageOf(Movements, query.Paging));
        }

        public Task<ApiResult<ItemLookupResponse>> LookupItemAsync(string code, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ApiResult<StockMovementCreatedResponse>> ReceiveStockAsync(ReceiveStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            Record("Receipt", request, idempotencyKey);

        public Task<ApiResult<StockMovementCreatedResponse>> TransferStockAsync(TransferStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            Record("Transfer", request, idempotencyKey);

        public Task<ApiResult<StockMovementCreatedResponse>> AdjustStockAsync(AdjustStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            Record("Adjustment", request, idempotencyKey);

        public Task<ApiResult<StockMovementCreatedResponse>> RecordDamageAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            Record("Damage", request, idempotencyKey);

        public Task<ApiResult<StockMovementCreatedResponse>> RecordDonationAsync(DamageOrDonationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
            Record("Donation", request, idempotencyKey);

        private Task<ApiResult<StockMovementCreatedResponse>> Record(string kind, object request, string? key)
        {
            Commands.Add(new CommandCall(kind, request, key));
            return Task.FromResult(CommandResults.Dequeue());
        }
    }

    private sealed class FakeCatalogApiClient : ICatalogApiClient
    {
        public List<VariantResponse> Variants { get; } = [];

        public List<ProductResponse> Products { get; } = [];

        public List<WoodSpeciesNameResponse> Species { get; } = [];

        public List<VariantListQuery> VariantQueries { get; } = [];

        public List<ProductListQuery> ProductQueries { get; } = [];

        public bool FailVariants { get; set; }

        public Task<ApiResult<PagedResponse<VariantResponse>>> ListVariantsAsync(VariantListQuery query, CancellationToken cancellationToken = default)
        {
            VariantQueries.Add(query);
            return Task.FromResult(FailVariants
                ? ApiResult.Failure<PagedResponse<VariantResponse>>(Error(ApiErrorKind.Server))
                : PageOf(Variants, query.Paging));
        }

        public Task<ApiResult<PagedResponse<ProductResponse>>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken = default)
        {
            ProductQueries.Add(query);
            return Task.FromResult(PageOf(Products, query.Paging));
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

        public Task<ApiResult<IReadOnlyList<WoodSpeciesNameResponse>>> ListWoodSpeciesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success<IReadOnlyList<WoodSpeciesNameResponse>>(Species));

        public Task<ApiResult<IReadOnlyList<CareProfileVersionResponse>>> GetCareProfileVersionsAsync(Guid careProfileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ApiResult<CareProfileVersionResponse>> AddCareProfileVersionAsync(Guid careProfileId, AddCareVersionContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
