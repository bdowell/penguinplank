using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Catalog;

namespace PenguinPlank.UnitTests.Fulfillment;

public sealed class FulfillmentStockPolicyTests
{
    private static readonly WorkshopLocationFacts s_ready = new(WorkshopLinkedToShopify: true, AnyInventorySynced: true);

    private static VariantStockFacts Facts(TrackingMode mode = TrackingMode.Quantity, bool linked = true, params int[] counts) =>
        new(Guid.NewGuid(), mode, linked, counts);

    [Fact]
    public void Resolve_ReportedAtTheWorkshop_IsVerified() =>
        Assert.Equal((5, StockUnknownReason.None), FulfillmentStockPolicy.Resolve(s_ready, Facts(counts: [5])));

    [Fact]
    public void Resolve_ReportedZero_IsAVerifiedZero() =>
        Assert.Equal((0, StockUnknownReason.None), FulfillmentStockPolicy.Resolve(s_ready, Facts(counts: [0])));

    [Fact]
    public void Resolve_OversoldInShopify_CountsAsZero() =>
        Assert.Equal((0, StockUnknownReason.None), FulfillmentStockPolicy.Resolve(s_ready, Facts(counts: [-3])));

    [Fact]
    public void Resolve_LinkedButNoRecordAtTheWorkshop_IsUnknownNotZero() =>
        Assert.Equal((null, StockUnknownReason.NoInventoryRecord), FulfillmentStockPolicy.Resolve(s_ready, Facts()));

    [Fact]
    public void Resolve_VariantNotLinked_NamesThatReason() =>
        Assert.Equal((null, StockUnknownReason.VariantNotLinked), FulfillmentStockPolicy.Resolve(s_ready, Facts(linked: false, counts: [9])));

    [Fact]
    public void Resolve_SerializedVariant_NamesThatReason() =>
        Assert.Equal((null, StockUnknownReason.SerializedTracking), FulfillmentStockPolicy.Resolve(s_ready, Facts(TrackingMode.Serialized, counts: [9])));

    [Fact]
    public void Resolve_WorkshopNotLinkedToShopify_NamesThatReasonBeforeAnyVariantCheck() =>
        Assert.Equal(
            (null, StockUnknownReason.WorkshopNotLinkedToShopify),
            FulfillmentStockPolicy.Resolve(new WorkshopLocationFacts(false, false), Facts(linked: false)));

    [Fact]
    public void Resolve_NothingSyncedYet_NamesThatReason() =>
        Assert.Equal(
            (null, StockUnknownReason.NoInventorySynced),
            FulfillmentStockPolicy.Resolve(new WorkshopLocationFacts(true, false), Facts()));
}
