using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Web.Catalog;

namespace PenguinPlank.UnitTests.Web;

public sealed class ShopifyStockTextTests
{
    private static readonly Guid s_variantId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Count_KnownQuantity_ShowsTheNumberAndNeedsNoExplanation()
    {
        var item = new FulfillmentStockItemResponse(s_variantId, 1234);

        Assert.Equal(1234.ToString("N0", System.Globalization.CultureInfo.CurrentCulture), ShopifyStockText.Count(item));
        Assert.Null(ShopifyStockText.Explanation(item));
    }

    [Fact]
    public void Count_ReportedZero_IsZeroNotUnknown()
    {
        var item = new FulfillmentStockItemResponse(s_variantId, 0);

        Assert.Equal("0", ShopifyStockText.Count(item));
        Assert.Null(ShopifyStockText.Explanation(item));
    }

    [Fact]
    public void Count_UnknownQuantity_IsUnknownAndNamesTheReason()
    {
        var item = new FulfillmentStockItemResponse(s_variantId, null, "VariantNotLinked");

        Assert.Equal(ShopifyStockText.Unknown, ShopifyStockText.Count(item));
        Assert.Equal("This variant is not linked to a Shopify variant.", ShopifyStockText.Explanation(item));
    }

    [Fact]
    public void Count_UnreadableCounts_IsUnknownAndSaysTheCountsCouldNotBeRead()
    {
        Assert.Equal(ShopifyStockText.Unknown, ShopifyStockText.Count(null));
        Assert.Equal(ShopifyStockText.ReadFailedExplanation, ShopifyStockText.Explanation(null));
    }

    [Fact]
    public void Total_MixedCounts_SumsKnownUnitsAndCountsTheUnknownVariants()
    {
        FulfillmentStockItemResponse?[] items =
        [
            new FulfillmentStockItemResponse(Guid.NewGuid(), 3),
            new FulfillmentStockItemResponse(Guid.NewGuid(), -2),
            new FulfillmentStockItemResponse(Guid.NewGuid(), null, "NoInventoryRecord"),
            null,
        ];

        (long units, int unknown) = ShopifyStockText.Total(items);

        Assert.Equal(3, units);
        Assert.Equal(2, unknown);
    }

    [Fact]
    public void AsOf_SyncedItem_SaysWhenAndUnsyncedSaysNothing()
    {
        var synced = new FulfillmentStockItemResponse(s_variantId, 1, null, new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));

        Assert.StartsWith("as of ", ShopifyStockText.AsOf(synced), StringComparison.Ordinal);
        Assert.Null(ShopifyStockText.AsOf(new FulfillmentStockItemResponse(s_variantId, 1)));
        Assert.Null(ShopifyStockText.AsOf(null));
    }
}
