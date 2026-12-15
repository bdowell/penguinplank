namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>A request to create a delivery link for one prepared image. Only the token hash is supplied.</summary>
/// <param name="LinkId">The new link id.</param>
/// <param name="PreparedImageId">The prepared image the link serves.</param>
/// <param name="ApprovalId">The approval the link belongs to.</param>
/// <param name="TokenHash">The SHA-256 of the issued token.</param>
/// <param name="IssuedAtUtc">When the link was issued.</param>
/// <param name="ExpiresAtUtc">When the link expires; later than <paramref name="IssuedAtUtc"/>.</param>
public sealed record NewDeliveryLink(
    Guid LinkId,
    Guid PreparedImageId,
    Guid ApprovalId,
    DeliveryTokenHash TokenHash,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc);
