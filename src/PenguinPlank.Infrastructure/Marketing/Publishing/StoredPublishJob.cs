using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>Persistence row of a publish job (table <c>PublishJobs</c>). The job row is the only write fence.</summary>
internal sealed class StoredPublishJob : VersionedEntity
{
    public Guid ApprovalId { get; set; }
    public PublishStatus Status { get; set; }
    public HoldReason? HoldReason { get; set; }
    public string? RemoteContainerId { get; set; }
    public string? RemotePostId { get; set; }
    public string? RemotePostUrl { get; set; }
    public DateTimeOffset? ContainerReadyAtUtc { get; set; }
    public long FencingToken { get; set; }
    public Guid? CurrentAttemptId { get; set; }
    public DateTimeOffset? ClaimedAtUtc { get; set; }
    public DateTimeOffset? LeaseExpiresAtUtc { get; set; }
    public DateTimeOffset? NextAttemptAtUtc { get; set; }
    public DateTimeOffset? FailedAtUtc { get; set; }
    public DateTimeOffset? TerminalAtUtc { get; set; }
    public string? LastErrorRedacted { get; set; }
}
