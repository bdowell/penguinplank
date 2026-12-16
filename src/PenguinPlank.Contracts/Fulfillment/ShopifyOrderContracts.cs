namespace PenguinPlank.Contracts.Fulfillment;

/// <summary>A line of a Shopify order in the local snapshot.</summary>
/// <param name="Id">The local line.</param>
/// <param name="Title">The product title at the time of the order.</param>
/// <param name="VariantTitle">The variant title at the time of the order.</param>
/// <param name="Sku">The SKU at the time of the order.</param>
/// <param name="VariantId">The catalog variant it plans as, or <see langword="null"/> when unmatched.</param>
/// <param name="IsManualMatch">Whether the owner chose the variant.</param>
/// <param name="VariantLabel">The matched product's name.</param>
/// <param name="MatchedSku">The matched product's SKU.</param>
/// <param name="CurrentQuantity">The units ordered, excluding removed units.</param>
/// <param name="RemainingAtWorkshop">The unfulfilled units assigned to the workshop.</param>
/// <param name="RemainingElsewhere">The unfulfilled units assigned to another Shopify location.</param>
/// <param name="ETag">The line's version, sent as If-Match to change its match.</param>
public sealed record ShopifyOrderLineResponse(
    Guid Id, string Title, string? VariantTitle, string? Sku, Guid? VariantId, bool IsManualMatch, string? VariantLabel, string? MatchedSku,
    int CurrentQuantity, int RemainingAtWorkshop, int RemainingElsewhere, string ETag);

/// <summary>A Shopify order in the local snapshot.</summary>
/// <param name="Id">The local order.</param>
/// <param name="ShopifyOrderId">The Shopify order global id.</param>
/// <param name="Name">The order name, for example "#1042".</param>
/// <param name="OrderedAtUtc">When it was placed.</param>
/// <param name="ShopifyShipBy">Shopify's explicit fulfill-by date for the workshop's items.</param>
/// <param name="PlanningShipBy">The owner's planning ship-by date.</param>
/// <param name="FinancialStatus">Shopify's payment status.</param>
/// <param name="FulfillmentStatus">Shopify's fulfillment status.</param>
/// <param name="Location">Workshop, Elsewhere, Mixed or Unverified.</param>
/// <param name="HoldReason">Fulfillment holds on the workshop's items.</param>
/// <param name="IsPaymentPending">Whether payment is not complete.</param>
/// <param name="LinkedFaireOrderId">The Faire order it is linked to; its demand is planned through that order.</param>
/// <param name="LinkedFaireOrderNumber">That Faire order's number.</param>
/// <param name="SuspectedDuplicate">Whether it looks like a Faire order but is not linked to one.</param>
/// <param name="SuspectedFaireOrderNumber">The imported Faire order it may duplicate.</param>
/// <param name="DuplicateDecision">None or Separate.</param>
/// <param name="Closure">Open, Fulfilled, Cancelled or Closed.</param>
/// <param name="IsPlanned">Whether it is planned as Shopify demand.</param>
/// <param name="ETag">The order's version, sent as If-Match to change it.</param>
/// <param name="Lines">The lines.</param>
/// <param name="ProductionNotes">How Shopify changes affect batches made for it.</param>
/// <param name="CustomerName">The customer's name when Shopify allowed it to be read, otherwise <see langword="null"/>.</param>
public sealed record ShopifyOrderResponse(
    Guid Id,
    string ShopifyOrderId,
    string Name,
    DateTimeOffset OrderedAtUtc,
    DateOnly? ShopifyShipBy,
    DateOnly? PlanningShipBy,
    string? FinancialStatus,
    string? FulfillmentStatus,
    string Location,
    string? HoldReason,
    bool IsPaymentPending,
    Guid? LinkedFaireOrderId,
    string? LinkedFaireOrderNumber,
    bool SuspectedDuplicate,
    string? SuspectedFaireOrderNumber,
    string DuplicateDecision,
    string Closure,
    bool IsPlanned,
    string ETag,
    IReadOnlyList<ShopifyOrderLineResponse> Lines,
    IReadOnlyList<string> ProductionNotes,
    string? CustomerName = null);

/// <summary>Reserved units credited to one order.</summary>
/// <param name="Channel">Shopify, or Faire for a Faire order linked to a Shopify order.</param>
/// <param name="OrderId">The local order.</param>
/// <param name="VariantId">The variant.</param>
/// <param name="Units">The reserved units that are physically on hand.</param>
public sealed record ShopifyReservationResponse(string Channel, Guid OrderId, Guid VariantId, int Units);

/// <summary>How one variant's reserved units were decided.</summary>
/// <param name="VariantId">The variant.</param>
/// <param name="OnHand">Shopify's on-hand count at the workshop.</param>
/// <param name="Committed">Shopify's committed count at the workshop.</param>
/// <param name="Available">Shopify's available count at the workshop.</param>
/// <param name="Supported">The reserved units physically on hand.</param>
/// <param name="Demand">The unfulfilled units open Shopify orders need at the workshop.</param>
/// <param name="Notes">Why fewer reserved units were allocated, or what is uncertain.</param>
public sealed record ShopifyVariantReservationResponse(Guid VariantId, int? OnHand, int? Committed, int? Available, int? Supported, int Demand, IReadOnlyList<string> Notes);

/// <summary>The Shopify order snapshot for Order Planning.</summary>
/// <param name="IsConnected">Whether the workshop's Shopify connection is set up.</param>
/// <param name="ConnectionProblem">Why it is not.</param>
/// <param name="LastSuccessAtUtc">When orders were last read completely.</param>
/// <param name="LastAttemptAtUtc">When a read was last attempted.</param>
/// <param name="LastError">Why the last attempt failed, when it did.</param>
/// <param name="LastNote">A note about the last successful read.</param>
/// <param name="Orders">Open orders, and closed orders that still have batches in progress.</param>
/// <param name="Reservations">Reserved units per order.</param>
/// <param name="Variants">How each variant's reserved units were decided.</param>
/// <param name="AdminOrdersUrl">The store's Shopify admin orders address; an order's link is this plus "/" and its numeric id.</param>
public sealed record ShopifyOrdersResponse(
    bool IsConnected,
    string? ConnectionProblem,
    DateTimeOffset? LastSuccessAtUtc,
    DateTimeOffset? LastAttemptAtUtc,
    string? LastError,
    string? LastNote,
    IReadOnlyList<ShopifyOrderResponse> Orders,
    IReadOnlyList<ShopifyReservationResponse> Reservations,
    IReadOnlyList<ShopifyVariantReservationResponse> Variants,
    string? AdminOrdersUrl = null);

/// <summary>The result of refreshing Shopify orders.</summary>
/// <param name="OpenOrders">Open orders in the snapshot.</param>
/// <param name="Closed">Orders that left planning.</param>
/// <param name="Note">A note about the read.</param>
public sealed record ShopifyOrderRefreshResponse(int OpenOrders, int Closed, string? Note);

/// <summary>Sets or clears the owner's planning ship-by date.</summary>
/// <param name="ShipBy">The date, or <see langword="null"/> to clear it.</param>
public sealed record SetShopifyOrderShipByContract(DateOnly? ShipBy);

/// <summary>Sets or clears the owner's catalog match for a line.</summary>
/// <param name="VariantId">The variant, or <see langword="null"/> to use the Shopify link.</param>
public sealed record SetShopifyOrderLineVariantContract(Guid? VariantId);

/// <summary>Records whether a suspected Faire duplicate is a separate order.</summary>
/// <param name="Decision">None or Separate.</param>
public sealed record SetShopifyDuplicateDecisionContract(string Decision);
