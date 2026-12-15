using PenguinPlank.Domain.Marketing.Publishing;

namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>A read model of an approval. It carries no persistence type.</summary>
/// <param name="ApprovalId">The approval id.</param>
/// <param name="DraftId">The planner draft.</param>
/// <param name="Platform">The platform (one approval per Destination).</param>
/// <param name="State">The approval state.</param>
/// <param name="Snapshot">The immutable snapshot.</param>
/// <param name="Schedule">The scheduling display facts.</param>
/// <param name="CreatedBy">The Owner actor id.</param>
/// <param name="CreatedAtUtc">When the approval was created.</param>
/// <param name="StateChangedAtUtc">When the state last changed.</param>
/// <param name="InvalidatedTrigger">The trigger that invalidated the approval, or <see langword="null"/>.</param>
/// <param name="JobId">The job created with the approval. An Approved approval always has one.</param>
/// <param name="Version">The optimistic-concurrency version.</param>
public sealed record ApprovalRecord(
    Guid ApprovalId,
    Guid DraftId,
    PublishingPlatform Platform,
    ApprovalState State,
    ApprovalSnapshot Snapshot,
    ApprovalScheduleMetadata Schedule,
    Guid CreatedBy,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset StateChangedAtUtc,
    InvalidationTrigger? InvalidatedTrigger,
    Guid? JobId,
    StoreVersion Version);
