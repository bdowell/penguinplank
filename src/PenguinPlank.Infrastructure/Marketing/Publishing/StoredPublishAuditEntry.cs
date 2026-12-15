using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>Persistence row of an append-only publishing audit entry (table <c>PublishAuditEntries</c>).</summary>
internal sealed class StoredPublishAuditEntry : Entity
{
    public DateTimeOffset OccurredAtUtc { get; set; }
    public PublishAuditActorType ActorType { get; set; }
    public Guid? ActorId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public Guid? ApprovalId { get; set; }
    public Guid? JobId { get; set; }
    public string DetailRedacted { get; set; } = string.Empty;
    public string? OwnerAuthorizationRef { get; set; }
}
