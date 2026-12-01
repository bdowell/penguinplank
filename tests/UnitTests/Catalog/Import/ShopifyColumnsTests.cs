using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class ShopifyColumnsTests
{
    [Theory]
    [InlineData("Handle")]
    [InlineData("  title ")]
    [InlineData("BODY (HTML)")]
    [InlineData("Type")]
    [InlineData("Status")]
    [InlineData("Option1 Name")]
    [InlineData("option3 value")]
    [InlineData("Variant SKU")]
    [InlineData("Variant Price")]
    [InlineData("Variant Barcodes")]
    [InlineData("Image Src")]
    [InlineData("Published")]
    public void IsRetained_RetainedHeader_ReturnsTrue(string header)
    {
        Assert.True(ShopifyColumns.IsRetained(header));
    }

    [Theory]
    [InlineData("Cost per item")]
    [InlineData("Variant Barcode")]
    [InlineData("Option4 Name")]
    [InlineData("Tags")]
    [InlineData("")]
    public void IsRetained_OtherHeader_ReturnsFalse(string header)
    {
        Assert.False(ShopifyColumns.IsRetained(header));
    }

    [Theory]
    [InlineData("Wood type (product.metafields.custom.wood_type)")]
    [InlineData("Size (variant.metafields.shopify.size)")]
    [InlineData("  Size (VARIANT.METAFIELDS.shopify.size) ")]
    public void IsMetafield_MetafieldHeader_ReturnsTrue(string header)
    {
        Assert.True(ShopifyColumns.IsMetafield(header));
    }

    [Theory]
    [InlineData("Body (HTML)")]
    [InlineData("Handle")]
    [InlineData("Size (order.metafields.shopify.size)")]
    [InlineData("(product.metafields.custom.key)")]
    [InlineData("Wood (product.metafields.custom)")]
    public void IsMetafield_OtherHeader_ReturnsFalse(string header)
    {
        Assert.False(ShopifyColumns.IsMetafield(header));
    }
}
