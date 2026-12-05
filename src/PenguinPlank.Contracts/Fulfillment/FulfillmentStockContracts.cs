namespace PenguinPlank.Contracts.Fulfillment;

/// <summary>A location whose synced stock counts toward fulfillment.</summary>
public sealed record FulfillmentLocationResponse(Guid LocationId, string Name);

/// <summary>The sellable quantity of one variant; <see cref="AvailableQuantity"/> is absent when it cannot be verified.</summary>
public sealed record FulfillmentStockItemResponse(Guid VariantId, int? AvailableQuantity);

/// <summary>Synced finished-goods quantities for a set of variants.</summary>
public sealed record FulfillmentStockResponse(
    IReadOnlyList<FulfillmentLocationResponse> Locations,
    IReadOnlyList<FulfillmentStockItemResponse> Items);
