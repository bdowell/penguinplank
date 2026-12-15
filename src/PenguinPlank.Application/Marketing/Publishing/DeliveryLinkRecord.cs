using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>A read model of a delivery link. It never carries the token, only identifiers and state.</summary>
/// <param name="LinkId">The link id.</param>
/// <param name="PreparedImageId">The prepared image.</param>
/// <param name="ApprovalId">The approval.</param>
/// <param name="IssuedAtUtc">When the link was issued.</param>
/// <param name="RevokedAtUtc">When the link was revoked, or <see langword="null"/>.</param>
/// <param name="ServeCount">How many times the link served the image.</param>
/// <param name="State">The state <see cref="DeliveryUrlPolicy"/> evaluates (expiry, revoked, image purged).</param>
public sealed record DeliveryLinkRecord(
    Guid LinkId,
    Guid PreparedImageId,
    Guid ApprovalId,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset? RevokedAtUtc,
    int ServeCount,
    DeliveryLink State);
