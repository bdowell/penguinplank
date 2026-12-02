namespace PenguinPlank.Application.Production;

/// <summary>The inputs for moving a line or sublot to another stage (requirements 4.1 to 4.3, 4.8, 4.9).</summary>
public sealed record StageTransitionRequest
{
    /// <summary>The batch the line belongs to.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The line or sublot to move.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The opaque row-version token the transition must match (the <c>If-Match</c> value).</summary>
    public string? ExpectedVersion { get; init; }

    /// <summary>The stage to enter. It must be defined in the batch's workflow snapshot.</summary>
    public Guid? TargetStageId { get; init; }

    /// <summary>An optional note recorded with the transition.</summary>
    public string? Note { get; init; }

    /// <summary>
    /// The reason for overriding an active wait. Only an Owner's reason has effect. It is recorded only when it
    /// overrides a wait that is still active.
    /// </summary>
    public string? WaitOverrideReason { get; init; }
}

/// <summary>The inputs for splitting a line into sublots (requirements 4.4 to 4.6).</summary>
public sealed record SplitLineRequest
{
    /// <summary>The batch the line belongs to.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The line to split.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The opaque row-version token of the line being split (the <c>If-Match</c> value).</summary>
    public string? ExpectedVersion { get; init; }

    /// <summary>The sublot quantities, which must add up to the quantity of the line.</summary>
    public IReadOnlyList<int?>? Quantities { get; init; }
}

/// <summary>The inputs for an Owner correction of a line's stage (requirement 4.10).</summary>
public sealed record StageCorrectionRequest
{
    /// <summary>The batch the line belongs to.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The line or sublot to correct.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The opaque row-version token the correction must match (the <c>If-Match</c> value).</summary>
    public string? ExpectedVersion { get; init; }

    /// <summary>The stage the line really is at. It must be defined in the batch's workflow snapshot.</summary>
    public Guid? TargetStageId { get; init; }

    /// <summary>Why the correction is needed. Required and not blank.</summary>
    public string? Reason { get; init; }
}

/// <summary>The state of a line after a stage change.</summary>
/// <param name="LineId">The line identifier.</param>
/// <param name="CurrentStageId">The stage the line is now at.</param>
/// <param name="WaitUntilUtc">The earliest instant the line may leave the stage, if the stage has a wait.</param>
/// <param name="ETag">The strong ETag of the line's new row version.</param>
public sealed record LineProgressResult(Guid LineId, Guid CurrentStageId, DateTimeOffset? WaitUntilUtc, string ETag);

/// <summary>The result of a split.</summary>
/// <param name="ParentLineId">The line that was split.</param>
/// <param name="ParentETag">The strong ETag of the parent line's new row version.</param>
/// <param name="Sublots">The created sublots in the order requested.</param>
public sealed record SplitLineResult(Guid ParentLineId, string ParentETag, IReadOnlyList<SublotResult> Sublots);

/// <summary>One created sublot.</summary>
/// <param name="LineId">The sublot identifier.</param>
/// <param name="PlannedQuantity">The sublot quantity.</param>
/// <param name="ETag">The strong ETag of the sublot's row version.</param>
public sealed record SublotResult(Guid LineId, int PlannedQuantity, string ETag);
