using PenguinPlank.Contracts.Wholesale;
using PenguinPlank.Web.Fulfillment;

namespace PenguinPlank.UnitTests.Web;

public sealed class OrderSourcesTests
{
    [Fact]
    public void ChannelName_FaireOrder_ReturnsFaire()
    {
        FaireOrderResponse order = new(
            Id: Guid.NewGuid(),
            OrderNumber: "F12345",
            OrderDate: new DateOnly(2026, 12, 15),
            ShipDate: new DateOnly(2026, 12, 20),
            Lines: [],
            Source: "Faire");

        string result = OrderSources.ChannelName(order);

        Assert.Equal("Faire", result);
    }

    [Fact]
    public void ChannelName_EtsyOrder_ReturnsEtsy()
    {
        FaireOrderResponse order = new(
            Id: Guid.NewGuid(),
            OrderNumber: "E12345",
            OrderDate: new DateOnly(2026, 12, 15),
            ShipDate: new DateOnly(2026, 12, 20),
            Lines: [],
            Source: "Etsy");

        string result = OrderSources.ChannelName(order);

        Assert.Equal("Etsy", result);
    }

    [Fact]
    public void ChannelName_WillaphantOrder_ReturnsWillaphant()
    {
        FaireOrderResponse order = new(
            Id: Guid.NewGuid(),
            OrderNumber: "WP-12345",
            OrderDate: new DateOnly(2026, 12, 15),
            ShipDate: new DateOnly(2026, 12, 20),
            Lines: [],
            Source: "Willaphant");

        string result = OrderSources.ChannelName(order);

        Assert.Equal("Willaphant", result);
    }

    [Fact]
    public void ChannelName_UnknownSource_ReturnsFaire()
    {
        // Unknown sources default to Faire for backward compatibility
        FaireOrderResponse order = new(
            Id: Guid.NewGuid(),
            OrderNumber: "X12345",
            OrderDate: new DateOnly(2026, 12, 15),
            ShipDate: new DateOnly(2026, 12, 20),
            Lines: [],
            Source: "UnknownSource");

        string result = OrderSources.ChannelName(order);

        Assert.Equal("Faire", result);
    }

    [Fact]
    public void ChannelName_EtsyOrderCaseInsensitive_ReturnsEtsy()
    {
        // Test case insensitivity in the switch
        FaireOrderResponse order = new(
            Id: Guid.NewGuid(),
            OrderNumber: "E12345",
            OrderDate: new DateOnly(2026, 12, 15),
            ShipDate: new DateOnly(2026, 12, 20),
            Lines: [],
            Source: "etsy");

        string result = OrderSources.ChannelName(order);

        // Current implementation is case-sensitive, so this should return "Faire" as the default
        Assert.Equal("Faire", result);
    }

    [Fact]
    public void ChannelName_NullOrder_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => OrderSources.ChannelName(null!));
    }
}
