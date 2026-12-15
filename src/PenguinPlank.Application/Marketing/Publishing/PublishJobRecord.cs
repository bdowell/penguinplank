using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>A read model of a publish job. It carries no persistence type.</summary>
/// <param name="JobId">The job id.</param>
/// <param name="ApprovalId">The approval this job publishes. One job exists per approval.</param>
/// <param name="Platform">The platform.</param>
/// <param name="Status">The current status.</param>
/// <param name="HoldReason">The hold reason while <see cref="PublishStatus.Held"/>; otherwise <see langword="null"/>.</param>
/// <param name="FencingToken">The current fencing token; 0 until the first claim.</param>
/// <param name="CurrentAttemptId">The attempt of the latest claim, or <see langword="null"/> before the first claim.</param>
/// <param name="ClaimedAtUtc">When the current lease was taken, or <see langword="null"/> when no lease is held.</param>
/// <param name="LeaseExpiresAtUtc">When the current lease ends, or <see langword="null"/> when no lease is held.</param>
/// <param name="NextAttemptAtUtc">The earliest time of the next attempt, or <see langword="null"/>.</param>
/// <param name="FailedAtUtc">When the job became Failed (cleared on retry), or <see langword="null"/>.</param>
/// <param name="TerminalAtUtc">When the job became Published or Cancelled, or <see langword="null"/>.</param>
/// <param name="RemoteContainerId">The Instagram container id, or <see langword="null"/>.</param>
/// <param name="RemotePostId">The post or media id, or <see langword="null"/>.</param>
/// <param name="RemotePostUrl">The post URL as stored. Never assumed reconstructible from the post id.</param>
/// <param name="ContainerReadyAtUtc">When the container became ready, or <see langword="null"/>.</param>
/// <param name="LastErrorRedacted">The last redacted error text, or <see langword="null"/>.</param>
/// <param name="Version">The optimistic-concurrency version.</param>
public sealed record PublishJobRecord(
    Guid JobId,
    Guid ApprovalId,
    PublishingPlatform Platform,
    PublishStatus Status,
    HoldReason? HoldReason,
    long FencingToken,
    Guid? CurrentAttemptId,
    DateTimeOffset? ClaimedAtUtc,
    DateTimeOffset? LeaseExpiresAtUtc,
    DateTimeOffset? NextAttemptAtUtc,
    DateTimeOffset? FailedAtUtc,
    DateTimeOffset? TerminalAtUtc,
    string? RemoteContainerId,
    string? RemotePostId,
    string? RemotePostUrl,
    DateTimeOffset? ContainerReadyAtUtc,
    string? LastErrorRedacted,
    StoreVersion Version);
