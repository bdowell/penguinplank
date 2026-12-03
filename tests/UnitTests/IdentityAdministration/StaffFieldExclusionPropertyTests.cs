using System.Text.Json;
using System.Text.Json.Nodes;
using CsCheck;
using PenguinPlank.Api.Endpoints;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Markets;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
namespace UnitTests.IdentityAdministration;
/// <summary>
/// Property 31 (requirements 6.12, 9.14, 12.14, 14.7, 15.2): the Staff projection of every Phase B response kind
/// (Event, Sale, inventory balance and movement, EventReconciliation, Packing_List) omits every Owner-only field, and
/// otherwise equals the Owner projection. The projections come from the real contract mappers and are compared as the
/// JSON the API would write, so a new financial property is caught by name through
/// <see cref="StaffFieldExclusionPolicy.IsOwnerOnlyFieldName"/>.
/// </summary>
public class StaffFieldExclusionPropertyTests
{
    private const int Iterations = 1000;
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);
    private static readonly DateTime s_localTime = new(2026, 6, 6, 9, 0, 0, DateTimeKind.Unspecified);
    private static readonly DateTimeOffset s_instant = new(2026, 6, 1, 20, 0, 0, TimeSpan.Zero);
    private static readonly Gen<decimal> s_genMoney = Gen.Int[0, 1_000_000].Select(cents => cents / 100m);
    private static readonly string[] s_packingGroups = ["products", "consumables", "equipment"];
    private static readonly Gen<string> s_genText = Gen.String[Gen.Char.AlphaNumeric, 1, 20];

    [Fact]
    public void ToResponse_AnyEvent_StaffViewOmitsTheFeesAndKeepsEveryOtherField()
    {
        Gen.Select(s_genMoney, s_genMoney, s_genText, s_genText, Gen.Enum<EventStatus>()).Sample(
            sample =>
            {
                (decimal applicationFee, decimal boothFee, string name, string notes, EventStatus status) = sample;
                var view = new EventView
                {
                    EventId = Guid.NewGuid(),
                    Name = name,
                    Timezone = LocalDateConverter.BusinessTimeZoneId,
                    Start = s_localTime,
                    End = s_localTime.AddHours(8),
                    Status = status,
                    Notes = notes,
                    PublicationState = "Draft",
                    ApplicationFee = applicationFee,
                    BoothFee = boothFee,
                    CreatedAtUtc = s_instant,
                    ETagToken = "etag",
                };
                JsonNode owner = ToJson(EventContractMapper.ToResponse(view, Role.Owner));
                JsonNode staff = ToJson(EventContractMapper.ToResponse(view, Role.Staff));
                return HasOwnerOnlyField(owner) && StaffProjectionIsTheOwnerProjectionWithoutOwnerOnlyFields(owner, staff)
                    && staff["name"]?.GetValue<string>() == name && staff["notes"]?.GetValue<string>() == notes;
            },
            iter: Iterations);
    }

    [Fact]
    public void ToResponse_AnySale_StaffViewOmitsTheCostSnapshotsAndKeepsTheSaleAmounts()
    {
        Gen.Select(s_genMoney, s_genMoney, s_genMoney, Gen.Int[1, 9], Gen.Int[1, 4]).Sample(
            sample =>
            {
                (decimal cost, decimal price, decimal fee, int quantity, int lineCount) = sample;
                var view = new SaleView
                {
                    SaleId = Guid.NewGuid(),
                    Channel = "Market",
                    SaleDate = s_instant,
                    Subtotal = price,
                    DiscountTotal = 0m,
                    TaxTotal = 0m,
                    FeeTotal = fee,
                    GrandTotal = price,
                    CostSnapshot = cost,
                    CreatedAtUtc = s_instant,
                    Lines =
                    [
                        .. Enumerable.Range(0, lineCount).Select(_ => new SaleLineView
                        {
                            SaleLineId = Guid.NewGuid(),
                            VariantId = Guid.NewGuid(),
                            Quantity = quantity,
                            UnitPrice = price,
                            LineDiscount = 0m,
                            CostSnapshot = cost,
                        }),
                    ],
                };
                JsonNode owner = ToJson(SaleContractMapper.ToResponse(view, Role.Owner, s_zone));
                JsonNode staff = ToJson(SaleContractMapper.ToResponse(view, Role.Staff, s_zone));
                return HasOwnerOnlyField(owner)
                    && StaffProjectionIsTheOwnerProjectionWithoutOwnerOnlyFields(owner, staff)
                    && staff["grandTotal"]?.GetValue<decimal>() == price
                    && staff["lines"]?.AsArray().Count == lineCount;
            },
            iter: Iterations);
    }

    [Fact]
    public void ToResponse_AnyInventoryBalance_StaffViewOmitsTheCostsAndKeepsTheQuantity()
    {
        Gen.Select(s_genMoney, s_genMoney, Gen.Int[0, 500]).Sample(
            sample =>
            {
                (decimal unitCost, decimal totalCost, int quantity) = sample;
                var view = new InventoryBalanceView
                {
                    BalanceId = Guid.NewGuid(),
                    VariantId = Guid.NewGuid(),
                    LocationId = Guid.NewGuid(),
                    Quantity = quantity,
                    UnitCost = unitCost,
                    TotalCost = totalCost,
                    ETagToken = "etag",
                };
                JsonNode owner = ToJson(InventoryContractMapper.ToResponse(view, Role.Owner));
                JsonNode staff = ToJson(InventoryContractMapper.ToResponse(view, Role.Staff));
                return HasOwnerOnlyField(owner)
                    && StaffProjectionIsTheOwnerProjectionWithoutOwnerOnlyFields(owner, staff)
                    && staff["quantity"]?.GetValue<int>() == quantity;
            },
            iter: Iterations);
    }

    [Fact]
    public void ToResponse_AnyInventoryMovement_StaffViewOmitsTheCarriedCostAndKeepsTheLines()
    {
        Gen.Select(s_genMoney, Gen.Int[1, 50], Gen.Int[1, 4]).Sample(
            sample =>
            {
                (decimal carriedCost, int quantity, int lineCount) = sample;
                var view = new InventoryMovementView
                {
                    MovementId = Guid.NewGuid(),
                    MovementType = MovementType.Transfer,
                    MovementDate = s_instant,
                    Lines =
                    [
                        .. Enumerable.Range(0, lineCount).Select(_ => new InventoryMovementLineView
                        {
                            LineId = Guid.NewGuid(),
                            VariantId = Guid.NewGuid(),
                            Quantity = quantity,
                            CarriedCost = carriedCost,
                        }),
                    ],
                };
                JsonNode owner = ToJson(InventoryContractMapper.ToResponse(view, Role.Owner));
                JsonNode staff = ToJson(InventoryContractMapper.ToResponse(view, Role.Staff));
                return HasOwnerOnlyField(owner)
                    && StaffProjectionIsTheOwnerProjectionWithoutOwnerOnlyFields(owner, staff)
                    && staff["lines"]?.AsArray().Count == lineCount;
            },
            iter: Iterations);
    }

    [Fact]
    public void ToResponse_AnyEventReconciliation_CarriesNoOwnerOnlyFieldForAnyone()
    {
        Gen.Select(Gen.Int[0, 60], Gen.Int[0, 60], Gen.Int[-10, 10], Gen.Bool, s_genText).Sample(
            sample =>
            {
                (int transfersIn, int sales, int variance, bool isResolved, string label) = sample;
                var view = new EventReconciliationView
                {
                    EventId = Guid.NewGuid(),
                    Status = EventStatus.InProgress,
                    RowVersion = [1],
                    ReconciliationId = Guid.NewGuid(),
                    CanClose = isResolved,
                    Lines =
                    [
                        new EventReconciliationLineView
                        {
                            VariantId = Guid.NewGuid(),
                            Label = label,
                            OpeningQuantity = 0,
                            Receipts = 0,
                            TransfersIn = transfersIn,
                            RestockedReturns = 0,
                            Sales = -sales,
                            TransfersOut = 0,
                            Donations = 0,
                            Damage = 0,
                            Corrections = 0,
                            ExpectedEndingQuantity = transfersIn - sales,
                            CountedQuantity = transfersIn - sales + variance,
                            Variance = variance,
                            IsResolved = isResolved,
                            RequiresCount = false,
                            ResolutionReason = isResolved ? "counted" : null,
                        },
                    ],
                    RemainingStock =
                    [
                        new EventStockLine
                        {
                            VariantId = Guid.NewGuid(),
                            Label = label,
                            TrackingMode = TrackingMode.Quantity,
                            Quantity = transfersIn,
                            PieceIds = [],
                        },
                    ],
                };
                JsonNode response = ToJson(EventReconciliationContractMapper.ToResponse(view));
                return !HasOwnerOnlyField(response)
                    && response["lines"]?[0]?["variance"]?.GetValue<int>() == variance
                    && response["lines"]?[0]?["expectedEndingQuantity"]?.GetValue<int>() == transfersIn - sales;
            },
            iter: Iterations);
    }

    [Fact]
    public void ToResponse_AnyPackingList_CarriesNoOwnerOnlyFieldForAnyone()
    {
        Gen.Select(Gen.Enum<PackingItemKind>(), Gen.Int[0, 40], Gen.Int[0, 40], Gen.Int[0, 40], s_genText).Sample(
            sample =>
            {
                (PackingItemKind kind, int planned, int allocated, int packed, string label) = sample;
                var view = new PackingListView
                {
                    EventId = Guid.NewGuid(),
                    EventName = label,
                    ShortageCount = 0,
                    MissingEquipmentCount = 0,
                    UnfinishedProductCount = 0,
                    Groups =
                    [
                        new PackingListGroupView
                        {
                            Kind = kind,
                            Lines =
                            [
                                new PackingListLineView
                                {
                                    ItemId = Guid.NewGuid(),
                                    Kind = kind,
                                    Label = label,
                                    PlannedQuantity = planned,
                                    AllocatedQuantity = allocated,
                                    PackedQuantity = packed,
                                    IsChecked = false,
                                    ShortageQuantity = 0,
                                    IsMissingEquipment = false,
                                    IsUnfinishedProduct = false,
                                },
                            ],
                        },
                    ],
                };
                JsonNode response = ToJson(PackingListContractMapper.ToResponse(view));
                JsonNode?[] lines = [.. s_packingGroups.SelectMany(group => response[group]?.AsArray() ?? [])];
                return !HasOwnerOnlyField(response)
                    && lines.Length == 1
                    && lines[0]?["plannedQuantity"]?.GetValue<int>() == planned
                    && lines[0]?["packedQuantity"]?.GetValue<int>() == packed;
            },
            iter: Iterations);
    }

    private static JsonNode ToJson<T>(T response) => JsonNode.Parse(JsonSerializer.Serialize(response, s_json))!;

    // A staff-visible fee field is declared by "Type.Property"; the JSON name is the camel-cased property.
    private static bool IsOwnerOnly(string jsonName)
    {
        string propertyName = char.ToUpperInvariant(jsonName[0]) + jsonName[1..];
        bool staffVisible = StaffFieldExclusionPolicy.StaffVisibleFeeFields.Any(
            declared => declared.EndsWith("." + propertyName, StringComparison.Ordinal));
        return !staffVisible && StaffFieldExclusionPolicy.IsOwnerOnlyFieldName(propertyName);
    }

    private static bool HasOwnerOnlyField(JsonNode node) =>
        node switch
        {
            JsonObject obj => obj.Any(pair => IsOwnerOnly(pair.Key) || (pair.Value is not null && HasOwnerOnlyField(pair.Value))),
            JsonArray array => array.Any(item => item is not null && HasOwnerOnlyField(item)),
            _ => false,
        };

    private static JsonNode StripOwnerOnly(JsonNode node) =>
        node switch
        {
            JsonObject obj => new JsonObject(
                obj.Where(pair => !IsOwnerOnly(pair.Key))
                    .Select(pair => KeyValuePair.Create(pair.Key, pair.Value is null ? null : StripOwnerOnly(pair.Value)))),
            JsonArray array => new JsonArray([.. array.Select(item => item is null ? null : StripOwnerOnly(item))]),
            _ => node.DeepClone(),
        };

    // The Staff response carries no Owner-only field, and apart from those fields equals the Owner response.
    private static bool StaffProjectionIsTheOwnerProjectionWithoutOwnerOnlyFields(JsonNode owner, JsonNode staff) =>
        !HasOwnerOnlyField(staff) && JsonNode.DeepEquals(StripOwnerOnly(owner), staff);
}
