using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Catalog;

namespace PenguinPlank.UnitTests.Fulfillment;

public sealed class FulfillmentStockPolicyTests
{
    private static readonly SelectedLocationFacts s_ready = new(AnyLocationSelected: true, AnySelectedLocationInShopify: true, AnyInventorySynced: true);

    private static VariantStockFacts Facts(TrackingMode mode = TrackingMode.Quantity, bool linked = true, params int[] counts) =>
        new(Guid.NewGuid(), mode, linked, counts);

    [Fact]
    public void Resolve_ReportedAtTwoLocations_SumsThem() =>
        Assert.Equal((5, StockUnknownReason.None), FulfillmentStockPolicy.Resolve(s_ready, Facts(counts: [3, 2])));

    [Fact]
    public void Resolve_ReportedZero_IsAVerifiedZero() =>
        Assert.Equal((0, StockUnknownReason.None), FulfillmentStockPolicy.Resolve(s_ready, Facts(counts: [0])));

    [Fact]
    public void Resolve_OversoldLocation_CountsAsZeroAndDoesNotHideOtherStock() =>
        Assert.Equal((4, StockUnknownReason.None), FulfillmentStockPolicy.Resolve(s_ready, Facts(counts: [-3, 4])));

    [Fact]
    public void Resolve_LinkedButNoRecordAtSelectedLocations_IsUnknownNotZero() =>
        Assert.Equal((null, StockUnknownReason.NoInventoryRecord), FulfillmentStockPolicy.Resolve(s_ready, Facts()));

    [Fact]
    public void Resolve_VariantNotLinked_NamesThatReason() =>
        Assert.Equal((null, StockUnknownReason.VariantNotLinked), FulfillmentStockPolicy.Resolve(s_ready, Facts(linked: false, counts: [9])));

    [Fact]
    public void Resolve_SerializedVariant_NamesThatReason() =>
        Assert.Equal((null, StockUnknownReason.SerializedTracking), FulfillmentStockPolicy.Resolve(s_ready, Facts(TrackingMode.Serialized, counts: [9])));

    [Fact]
    public void Resolve_NoLocationSelected_NamesThatReasonBeforeAnyVariantCheck() =>
        Assert.Equal(
            (null, StockUnknownReason.NoLocationsSelected),
            FulfillmentStockPolicy.Resolve(new SelectedLocationFacts(false, false, false), Facts(linked: false)));

    [Fact]
    public void Resolve_SelectedLocationsAreNotShopifyLocations_NamesThatReason() =>
        Assert.Equal(
            (null, StockUnknownReason.SelectedLocationsNotInShopify),
            FulfillmentStockPolicy.Resolve(new SelectedLocationFacts(true, false, false), Facts(counts: [9])));

    [Fact]
    public void Resolve_NothingSyncedYet_NamesThatReason() =>
        Assert.Equal(
            (null, StockUnknownReason.NoInventorySynced),
            FulfillmentStockPolicy.Resolve(new SelectedLocationFacts(true, true, false), Facts()));
}
