using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Catalog;

namespace PenguinPlank.UnitTests.Fulfillment;

public sealed class FulfillmentStockPolicyTests
{
    private static VariantStockFacts Facts(TrackingMode mode = TrackingMode.Quantity, bool linked = true, int onHand = 0, int reserved = 0) =>
        new(Guid.NewGuid(), mode, linked, onHand, reserved);

    [Fact]
    public void Resolve_LinkedQuantityVariant_ReturnsOnHandMinusReserved() =>
        Assert.Equal(3, FulfillmentStockPolicy.Resolve(true, Facts(onHand: 5, reserved: 2)));

    [Fact]
    public void Resolve_LinkedVariantWithNoBalance_IsAVerifiedZero() =>
        Assert.Equal(0, FulfillmentStockPolicy.Resolve(true, Facts()));

    [Fact]
    public void Resolve_ReservedExceedsOnHand_NeverGoesNegative() =>
        Assert.Equal(0, FulfillmentStockPolicy.Resolve(true, Facts(onHand: 1, reserved: 4)));

    [Fact]
    public void Resolve_VariantNeverLinkedToShopify_IsUnknown() =>
        Assert.Null(FulfillmentStockPolicy.Resolve(true, Facts(linked: false, onHand: 9)));

    [Fact]
    public void Resolve_SerializedVariant_IsUnknown() =>
        Assert.Null(FulfillmentStockPolicy.Resolve(true, Facts(TrackingMode.Serialized, onHand: 9)));

    [Fact]
    public void Resolve_NoFulfillmentLocations_IsUnknown() =>
        Assert.Null(FulfillmentStockPolicy.Resolve(false, Facts(onHand: 9)));
}
