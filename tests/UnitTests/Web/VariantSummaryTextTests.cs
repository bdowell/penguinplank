using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Catalog;
using static PenguinPlank.UnitTests.Web.ProductListTestData;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Example tests for the variant count and price text (requirements 3.1 to 3.3).</summary>
public sealed class VariantSummaryTextTests
{
    private static readonly Guid s_productId = Guid.NewGuid();

    [Fact]
    public void For_NoVariants_ReturnsNoVariants()
    {
        Assert.Equal("No variants", VariantSummaryText.For([]));
    }

    [Fact]
    public void For_OneVariantWithPrice_ShowsSingularCountAndPrice()
    {
        Assert.Equal("1 variant · $45", VariantSummaryText.For([Variant(s_productId, 45m)]));
    }

    [Fact]
    public void For_ThreeVariantsSamePrice_ShowsOnePrice()
    {
        VariantResponse[] variants = [Variant(s_productId, 45m), Variant(s_productId, 45.00m), Variant(s_productId, 45m)];

        Assert.Equal("3 variants · $45", VariantSummaryText.For(variants));
    }

    [Fact]
    public void For_DifferentPrices_ShowsRangeWithEnDash()
    {
        VariantResponse[] variants = [Variant(s_productId, 85m), Variant(s_productId, 45m), Variant(s_productId, 60m)];

        Assert.Equal("3 variants · $45–$85", VariantSummaryText.For(variants));
    }

    [Fact]
    public void For_AllUnpriced_ShowsNoPrice()
    {
        VariantResponse[] variants = [Variant(s_productId), Variant(s_productId)];

        Assert.Equal("2 variants · No price", VariantSummaryText.For(variants));
    }

    [Fact]
    public void For_MixedPricedAndUnpriced_IgnoresUnpricedForRange()
    {
        VariantResponse[] variants = [Variant(s_productId, 45m), Variant(s_productId), Variant(s_productId, 85m)];

        Assert.Equal("3 variants · $45–$85", VariantSummaryText.For(variants));
    }

    [Fact]
    public void For_TwoCurrencies_ShowsRangePerCurrencyInCodeOrder()
    {
        VariantResponse[] variants =
        [
            Variant(s_productId, 85m, "USD"),
            Variant(s_productId, 60m, "CAD"),
            Variant(s_productId, 45m, "USD"),
            Variant(s_productId, 60m, "CAD"),
        ];

        Assert.Equal("4 variants · 60 CAD, $45–$85", VariantSummaryText.For(variants));
    }

    [Fact]
    public void For_DecimalPrices_ShowsTwoDecimals()
    {
        VariantResponse[] variants = [Variant(s_productId, 45.5m), Variant(s_productId, 85m), Variant(s_productId, 50.25m, "CAD")];

        Assert.Equal("3 variants · 50.25 CAD, $45.50–$85", VariantSummaryText.For(variants));
    }
}
