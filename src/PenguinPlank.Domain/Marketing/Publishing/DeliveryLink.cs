namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The facts that decide whether a Delivery URL may serve its image.</summary>
/// <param name="ExpiresAtUtc">The instant the link stops being served.</param>
/// <param name="IsRevoked">True when the link was revoked, for example when its job reached a terminal state.</param>
/// <param name="IsImagePurged">True when the Prepared Image bytes were purged.</param>
public sealed record DeliveryLink(DateTimeOffset ExpiresAtUtc, bool IsRevoked, bool IsImagePurged);
