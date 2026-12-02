using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>
/// An append-only record of a single stage transition for a <see cref="ProductionBatchLine"/>.
/// </summary>
/// <remarks>
/// Designed-only in Phase A (design Section 6). Stage history is <b>append-only</b>: rows are
/// inserted when a line enters/leaves a stage and are never mutated afterward, so this type
/// derives from <see cref="Entity"/> rather than <see cref="VersionedEntity"/> and carries no
/// concurrency token. Its parent foreign keys use the model-wide no-cascade-delete default so
/// production history is never destroyed by deleting a batch line.
/// </remarks>
public class StageHistory : Entity
{
    /// <summary>The longest accepted <see cref="Note"/> or <see cref="Reason"/>, in characters. It matches the column length.</summary>
    public const int MaximumTextLength = 500;

    /// <summary>The stage the line left (requirement 4.1). Null for a row written before transitions were recorded.</summary>
    public Guid? PriorStageId { get; set; }

    /// <summary>
    /// The user who submitted the transition or correction (requirements 4.1, 4.9). <see cref="Guid.Empty"/> for a
    /// row written before actors were recorded.
    /// </summary>
    public Guid ActorUserId { get; set; }

    /// <summary>The optional note the actor supplied with a transition (requirement 4.1).</summary>
    public string? Note { get; set; }

    /// <summary>
    /// Whether the row is a normal <see cref="StageHistoryEntryTypes.Transition"/> or an Owner
    /// <see cref="StageHistoryEntryTypes.Correction"/> (requirement 4.10).
    /// </summary>
    public string EntryType { get; set; } = StageHistoryEntryTypes.Transition;

    /// <summary>
    /// The Owner reason: the wait override reason on a transition (requirement 4.9) or the correction reason on a
    /// correction (requirement 4.10). Null when the transition overrode nothing.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>The <see cref="ProductionBatchLine"/> this transition belongs to. Required.</summary>
    public Guid ProductionBatchLineId { get; set; }

    /// <summary>The <see cref="WorkflowStage"/> the line transitioned into. Required.</summary>
    public Guid WorkflowStageId { get; set; }

    /// <summary>The instant the line entered the stage.</summary>
    public DateTimeOffset EnteredAtUtc { get; set; }

    /// <summary>The instant the line left the stage, if it has.</summary>
    public DateTimeOffset? ExitedAtUtc { get; set; }

    /// <summary>An optional note describing the disposition recorded at the transition.</summary>
    public string? Disposition { get; set; }
}
