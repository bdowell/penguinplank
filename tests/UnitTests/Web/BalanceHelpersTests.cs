using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Web.Catalog;
using PenguinPlank.Web.Operations;
using PenguinPlank.Web.Stock;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Example tests for the Inventory page balance helpers (requirements 2.1, 2.4 to 2.7 and 3.1 to 3.4).</summary>
public sealed class BalanceHelpersTests
{
    private static readonly Guid s_workshopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_walnutId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly IReadOnlyDictionary<Guid, WoodSpeciesName> s_species = new Dictionary<Guid, WoodSpeciesName>
    {
        [s_walnutId] = new WoodSpeciesName(s_walnutId, "Black Walnut", false),
    };

    private static readonly IReadOnlyDictionary<Guid, FulfillmentStockItemResponse> s_noStock =
        new Dictionary<Guid, FulfillmentStockItemResponse>();

    [Fact]
    public void Build_SeveralBalances_SortsByProductThenVariantThenSku()
    {
        Guid board = Guid.NewGuid();
        Guid coaster = Guid.NewGuid();
        VariantResponse boardLarge = Variant(board, "SKU-B2", "Large");
        VariantResponse boardDefault = Variant(board, "SKU-B1", null);
        VariantResponse coasterSet = Variant(coaster, "SKU-C1", "Set of 4");
        var names = new Dictionary<Guid, string> { [board] = " Board ", [coaster] = "coaster" };

        IReadOnlyList<BalanceRowModel> rows = BalanceRows.Build(
            [Balance(coasterSet, 1), Balance(boardLarge, 2), Balance(boardDefault, 3)],
            ById(boardLarge, boardDefault, coasterSet), names, s_species, s_noStock, stockRead: true);

        Assert.Equal(["SKU-B1", "SKU-B2", "SKU-C1"], rows.Select(row => row.Sku));
        Assert.Equal(["Board", "Board", "coaster"], rows.Select(row => row.ProductName));
        Assert.Equal(VariantNameText.DefaultName, rows[0].VariantName);
        Assert.Equal("Large", rows[1].VariantName);
    }

    [Fact]
    public void Build_ProductNameUnknown_UsesTheSku()
    {
        VariantResponse variant = Variant(Guid.NewGuid(), "SKU-X", "Small");

        BalanceRowModel row = BalanceRows.Build(
            [Balance(variant, 1)], ById(variant), new Dictionary<Guid, string>(), s_species, s_noStock, stockRead: true).Single();

        Assert.Equal("SKU-X", row.ProductName);
        Assert.Equal("Small", row.VariantName);
    }

    [Fact]
    public void Build_VariantUnknown_ShowsUnknownItemLastWithTheIdentifier()
    {
        VariantResponse known = Variant(Guid.NewGuid(), "SKU-Z", null);
        Guid missingId = Guid.NewGuid();
        InventoryBalanceResponse missing = Balance(missingId, 4);

        IReadOnlyList<BalanceRowModel> rows = BalanceRows.Build(
            [missing, Balance(known, 1)], ById(known), new Dictionary<Guid, string>(), s_species, s_noStock, stockRead: true);

        BalanceRowModel last = rows[^1];
        Assert.Equal(BalanceRows.UnknownItem, last.ProductName);
        Assert.Equal(string.Empty, last.VariantName);
        Assert.Equal(missingId.ToString("D"), last.Sku);
        Assert.Empty(last.Wood.Visible);
    }

    [Fact]
    public void Build_WoodComposition_UsesTheRecordedSpecies()
    {
        VariantResponse variant = Variant(Guid.NewGuid(), "SKU-W", "Cherry", [new WoodComponentContract { WoodSpeciesId = s_walnutId }]);

        BalanceRowModel row = BalanceRows.Build(
            [Balance(variant, 1)], ById(variant), new Dictionary<Guid, string>(), s_species, s_noStock, stockRead: true).Single();

        Assert.Equal(["Black Walnut"], row.Wood.Visible.Select(badge => badge.Name));
    }

    [Fact]
    public void Build_NoComposition_FallsBackToTheVariantName()
    {
        VariantResponse variant = Variant(Guid.NewGuid(), "SKU-W", "Cherry and Maple");

        BalanceRowModel row = BalanceRows.Build(
            [Balance(variant, 1)], ById(variant), new Dictionary<Guid, string>(), s_species, s_noStock, stockRead: true).Single();

        Assert.Equal(["Cherry", "Maple"], row.Wood.Visible.Select(badge => badge.Name));
    }

    [Fact]
    public void Build_ShopifyCountDiffers_SetsTheAbsoluteDifference()
    {
        VariantResponse variant = Variant(Guid.NewGuid(), "SKU-D", null);

        BalanceRowModel row = BuildWithStock(variant, localQuantity: 7, new FulfillmentStockItemResponse(variant.VariantId, 4));

        Assert.Equal(4, row.ShopifyCount);
        Assert.Equal(3, row.Difference);
        Assert.Equal("4", row.Shopify.Count);
    }

    [Fact]
    public void Build_ShopifyCountEqual_HasNoDifference()
    {
        VariantResponse variant = Variant(Guid.NewGuid(), "SKU-E", null);

        BalanceRowModel row = BuildWithStock(variant, localQuantity: 5, new FulfillmentStockItemResponse(variant.VariantId, 5));

        Assert.Equal(5, row.ShopifyCount);
        Assert.Null(row.Difference);
    }

    [Fact]
    public void Build_ShopifyCountUnknown_HasNoDifference()
    {
        VariantResponse variant = Variant(Guid.NewGuid(), "SKU-U", null);

        BalanceRowModel row = BuildWithStock(
            variant, localQuantity: 5, new FulfillmentStockItemResponse(variant.VariantId, null, "VariantNotLinked"));

        Assert.Null(row.ShopifyCount);
        Assert.Null(row.Difference);
        Assert.Equal(ShopifyStockText.Unknown, row.Shopify.Count);
    }

    [Fact]
    public void Build_StockNotRead_ShowsUnknownWithNoDifference()
    {
        VariantResponse variant = Variant(Guid.NewGuid(), "SKU-N", null);
        var stock = new Dictionary<Guid, FulfillmentStockItemResponse>
        {
            [variant.VariantId] = new FulfillmentStockItemResponse(variant.VariantId, 9),
        };

        BalanceRowModel row = BalanceRows.Build(
            [Balance(variant, 5)], ById(variant), new Dictionary<Guid, string>(), s_species, stock, stockRead: false).Single();

        Assert.Equal(new VariantStockView(ShopifyStockText.Unknown, null, false), row.Shopify);
        Assert.Null(row.ShopifyCount);
        Assert.Null(row.Difference);
    }

    [Fact]
    public void Apply_Text_MatchesProductVariantAndSkuIgnoringCase()
    {
        BalanceRowModel board = Row("Cutting Board", "Large", "SKU-100", 1);
        BalanceRowModel coaster = Row("Coaster", "Walnut", "SKU-200", 1);
        BalanceRowModel trivet = Row("Trivet", "Default", "TRV-300", 1);
        BalanceRowModel[] rows = [board, coaster, trivet];

        Assert.Equal([board], new BalanceFilter("  board ").Apply(rows));
        Assert.Equal([coaster], new BalanceFilter("WALNUT").Apply(rows));
        Assert.Equal([trivet], new BalanceFilter("trv-3").Apply(rows));
        Assert.Equal(rows, new BalanceFilter("   ").Apply(rows));
    }

    [Fact]
    public void Apply_Defaults_HideZeroOnAndOnlyDifferencesOff()
    {
        BalanceRowModel zero = Row("A", "Default", "SKU-1", 0);
        BalanceRowModel held = Row("B", "Default", "SKU-2", 3);
        var filter = new BalanceFilter(null);

        IReadOnlyList<BalanceRowModel> shown = filter.Apply([zero, held]);

        Assert.True(filter.HideZero);
        Assert.False(filter.OnlyDifferences);
        Assert.Equal([held], shown);
        Assert.Equal([zero, held], (filter with { HideZero = false }).Apply([zero, held]));
    }

    [Fact]
    public void Apply_OnlyDifferences_KeepsRowsWithADifference()
    {
        BalanceRowModel same = Row("A", "Default", "SKU-1", 3);
        BalanceRowModel differs = Row("B", "Default", "SKU-2", 3) with { ShopifyCount = 1, Difference = 2 };

        IReadOnlyList<BalanceRowModel> shown = new BalanceFilter(null, OnlyDifferences: true).Apply([same, differs]);

        Assert.Equal([differs], shown);
    }

    [Fact]
    public void For_OneUnitOneItem_UsesSingularWords()
    {
        Assert.Equal("1 unit across 1 item", BalanceSummaryText.For([Row("A", "Default", "SKU-1", 1)]));
    }

    [Fact]
    public void For_SeveralRows_UsesPluralWords()
    {
        BalanceRowModel[] rows = [Row("A", "Default", "SKU-1", 1200), Row("B", "Default", "SKU-2", 34)];

        Assert.Equal("1,234 units across 2 items", BalanceSummaryText.For(rows));
        Assert.Equal("0 units across 0 items", BalanceSummaryText.For([]));
    }

    [Fact]
    public void Show_OwnerWithAPositiveCost_ShowsTheColumns()
    {
        BalanceRowModel free = Row("A", "Default", "SKU-1", 1, unitCost: 0m);
        BalanceRowModel costed = Row("B", "Default", "SKU-2", 1, unitCost: 12.5m);

        Assert.True(BalanceCostColumns.Show([free, costed], isOwner: true));
    }

    [Fact]
    public void Show_OwnerWithAllZeroCosts_HidesTheColumns()
    {
        BalanceRowModel[] rows = [Row("A", "Default", "SKU-1", 1, unitCost: 0m), Row("B", "Default", "SKU-2", 1, unitCost: 0m)];

        Assert.False(BalanceCostColumns.Show(rows, isOwner: true));
    }

    [Fact]
    public void Show_Staff_HidesTheColumns()
    {
        BalanceRowModel[] rows = [Row("A", "Default", "SKU-1", 1, unitCost: null), Row("B", "Default", "SKU-2", 1, unitCost: 5m)];

        Assert.False(BalanceCostColumns.Show(rows, isOwner: false));
    }

    private static BalanceRowModel BuildWithStock(VariantResponse variant, int localQuantity, FulfillmentStockItemResponse item)
    {
        var stock = new Dictionary<Guid, FulfillmentStockItemResponse> { [variant.VariantId] = item };
        return BalanceRows.Build(
            [Balance(variant, localQuantity)], ById(variant), new Dictionary<Guid, string>(), s_species, stock, stockRead: true).Single();
    }

    private static BalanceRowModel Row(string product, string variant, string sku, int quantity, decimal? unitCost = null) =>
        new(Balance(Guid.NewGuid(), quantity, unitCost), product, variant, sku, new WoodBadgeSet([], 0),
            new VariantStockView(ShopifyStockText.Unknown, null, false), null, null);

    private static VariantResponse Variant(
        Guid productId, string sku, string? name, IReadOnlyList<WoodComponentContract>? wood = null) => new()
        {
            VariantId = Guid.NewGuid(),
            ProductId = productId,
            Sku = sku,
            Name = name,
            TrackingMode = "Quantity",
            UnitOfMeasure = "each",
            Currency = "USD",
            WoodComposition = wood ?? [],
            IsActive = true,
            ETag = "etag",
        };

    private static Dictionary<Guid, VariantResponse> ById(params VariantResponse[] variants) =>
        variants.ToDictionary(variant => variant.VariantId);

    private static InventoryBalanceResponse Balance(VariantResponse variant, int quantity) =>
        Balance(variant.VariantId, quantity);

    private static InventoryBalanceResponse Balance(Guid variantId, int quantity, decimal? unitCost = null) => new()
    {
        BalanceId = Guid.NewGuid(),
        VariantId = variantId,
        LocationId = s_workshopId,
        Quantity = quantity,
        UnitCost = unitCost,
        TotalCost = unitCost * quantity,
        ETag = "etag",
    };
}
