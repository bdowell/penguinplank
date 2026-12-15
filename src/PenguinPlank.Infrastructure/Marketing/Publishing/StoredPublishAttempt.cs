using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>Persistence row of one publish attempt (table <c>PublishAttempts</c>). Never deleted; outcome and remote ids are write-once.</summary>
internal sealed class StoredPublishAttempt : VersionedEntity
{
    public Guid JobId { get; set; }
    public string Destination { get; set; } = string.Empty;
    public int AttemptNumber { get; set; }
    public long FencingToken { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? PublishCallStartedAtUtc { get; set; }
    public DateTimeOffset? OutcomeRecordedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public AttemptOutcome Outcome { get; set; }
    public string? RemoteContainerId { get; set; }
    public string? RemotePostId { get; set; }
    public string? DetailRedacted { get; set; }
}
