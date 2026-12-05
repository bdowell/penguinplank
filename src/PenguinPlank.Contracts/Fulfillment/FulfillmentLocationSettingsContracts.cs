namespace PenguinPlank.Contracts.Fulfillment;

/// <summary>One active location and its fulfillment selection.</summary>
public sealed record FulfillmentLocationSettingResponse(Guid Id, string Name, string Code, string Type, bool Enabled, string ETag);

/// <summary>The owner's selection for one location.</summary>
public sealed record SetFulfillmentLocationContract(bool? Enabled);
