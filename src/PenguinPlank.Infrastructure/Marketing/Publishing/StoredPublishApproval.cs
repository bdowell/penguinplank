using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>
/// Persistence row of a publish approval (table <c>PublishApprovals</c>). Content columns are immutable; only the state
/// columns change, under the lifecycle triggers.
/// </summary>
internal sealed class StoredPublishApproval : VersionedEntity
{
    public Guid DraftId { get; set; }
    public PublishingPlatform Platform { get; set; }
    public ApprovalState State { get; set; }
    public string Caption { get; set; } = string.Empty;
    public Guid PreparedImageId { get; set; }
    public string PreparedImageSha256 { get; set; } = string.Empty;
    public DateTimeOffset PlannedAtUtc { get; set; }
    public DateTime PlannedLocalDateTime { get; set; }
    public string SchedulingZoneId { get; set; } = string.Empty;
    public AmbiguousOccurrence? FallbackOccurrence { get; set; }
    public PostIntent? PostIntent { get; set; }
    public ImageRemediationKind? ImageRemediationKind { get; set; }
    public string ImageRemediationParameters { get; set; } = string.Empty;
    public DateTimeOffset ImageConfirmedAtUtc { get; set; }
    public SocialSourceType SourceType { get; set; }
    public Guid SourceId { get; set; }
    public string AcknowledgedWarningCodes { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public string InvalidationFingerprint { get; set; } = string.Empty;
    public InvalidationTrigger? InvalidatedTrigger { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public DateTimeOffset StateChangedAtUtc { get; set; }
}
