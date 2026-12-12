using System.Globalization;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Web.Catalog;
using static PenguinPlank.UnitTests.Web.ProductListTestData;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Example tests for the Variants page helpers (requirements 2.1, 3.1 to 3.3, 4.4, 5.2 and 7.1).</summary>
public sealed class VariantListHelpersTests
{
    private static readonly Guid s_variantId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public void StockFor_PositiveCount_ShowsTheNumberWithoutNote()
    {
        var item = new FulfillmentStockItemResponse(s_variantId, 1234);

        VariantStockView view = VariantStockText.For(item, stockRead: true);

        Assert.Equal(1234.ToString("N0", CultureInfo.CurrentCulture), view.Count);
        Assert.Null(view.Note);
        Assert.False(view.Muted);
    }

    [Fact]
    public void StockFor_ZeroCount_ShowsZeroMutedAndOutOfStock()
    {
        var item = new FulfillmentStockItemResponse(s_variantId, 0);

        VariantStockView view = VariantStockText.For(item, stockRead: true);

        Assert.Equal(new VariantStockView("0", VariantStockText.OutOfStock, true), view);
    }

    [Fact]
    public void StockFor_UnknownCount_KeepsUnknownAndTheReason()
    {
        var item = new FulfillmentStockItemResponse(s_variantId, null, "VariantNotLinked");

        VariantStockView view = VariantStockText.For(item, stockRead: true);

        Assert.Equal(ShopifyStockText.Unknown, view.Count);
        Assert.Equal(ShopifyStockText.Explanation(item), view.Note);
        Assert.NotNull(view.Note);
        Assert.False(view.Muted);
    }

    [Fact]
    public void StockFor_StockNotRead_ShowsUnknownWithoutNote()
    {
        VariantStockView view = VariantStockText.For(null, stockRead: false);

        Assert.Equal(new VariantStockView(ShopifyStockText.Unknown, null, false), view);
    }

    [Fact]
    public void Group_SeveralProducts_SortsByNameIgnoringCase()
    {
        Guid trivet = Guid.NewGuid();
        Guid board = Guid.NewGuid();
        Guid coaster = Guid.NewGuid();
        VariantResponse[] variants = [Variant(trivet), Variant(board), Variant(coaster)];
        var names = new Dictionary<Guid, string> { [trivet] = "trivet", [board] = "Board", [coaster] = "Coaster" };

        IReadOnlyList<VariantGroup> groups = VariantGrouping.Group(variants, names);

        Assert.Equal(["Board", "Coaster", "trivet"], groups.Select(group => group.Name));
    }

    [Fact]
    public void Group_MissingAndBlankProductNames_AreUnknownProductLast()
    {
        Guid missing = Guid.NewGuid();
        Guid blank = Guid.NewGuid();
        Guid named = Guid.NewGuid();
        VariantResponse[] variants = [Variant(missing), Variant(blank), Variant(named)];
        var names = new Dictionary<Guid, string> { [blank] = "   ", [named] = "Zebra board" };

        IReadOnlyList<VariantGroup> groups = VariantGrouping.Group(variants, names);

        Assert.Equal(["Zebra board", VariantGrouping.UnknownProduct, VariantGrouping.UnknownProduct], groups.Select(group => group.Name));
        Assert.Equal([named, missing, blank], groups.Select(group => group.ProductId));
    }

    [Fact]
    public void Group_VariantsOfOneProduct_KeepInputOrder()
    {
        Guid board = Guid.NewGuid();
        Guid coaster = Guid.NewGuid();
        VariantResponse first = Variant(board, name: "Large");
        VariantResponse second = Variant(board, name: "Small");
        VariantResponse third = Variant(board, name: "Medium");
        VariantResponse[] variants = [first, Variant(coaster), second, third];
        var names = new Dictionary<Guid, string> { [board] = "Board", [coaster] = "Coaster" };

        VariantGroup group = VariantGrouping.Group(variants, names)[0];

        Assert.Equal(board, group.ProductId);
        Assert.Equal([first, second, third], group.Variants);
    }

    [Fact]
    public void Group_NoVariants_ReturnsNoGroups()
    {
        IReadOnlyList<VariantGroup> groups = VariantGrouping.Group([], new Dictionary<Guid, string>());

        Assert.Empty(groups);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NameFor_BlankName_IsDefault(string? name)
    {
        VariantResponse variant = Variant(Guid.NewGuid(), name: name);

        Assert.Equal(VariantNameText.DefaultName, VariantNameText.For(variant));
    }

    [Fact]
    public void NameFor_PaddedName_IsTrimmed()
    {
        VariantResponse variant = Variant(Guid.NewGuid(), name: "  Large walnut ");

        Assert.Equal("Large walnut", VariantNameText.For(variant));
    }

    [Theory]
    [InlineData(3, 10, "Showing 3 of 10 variants")]
    [InlineData(1, 1, "Showing 1 of 1 variant")]
    [InlineData(0, 4, "Showing 0 of 4 variants")]
    [InlineData(1, null, "Showing 1 variant")]
    [InlineData(5, null, "Showing 5 variants")]
    public void Summary_ShownAndTotal_WordsCountWithSingularOrPlural(int shown, int? total, string expected)
    {
        Assert.Equal(expected, VariantListText.Summary(shown, total));
    }

    [Theory]
    [InlineData(1, "Coaster \u00B7 1 variant")]
    [InlineData(3, "Coaster \u00B7 3 variants")]
    public void GroupHeader_NameAndCount_WordsCountWithSingularOrPlural(int count, string expected)
    {
        Assert.Equal(expected, VariantListText.GroupHeader("Coaster", count));
    }
}
