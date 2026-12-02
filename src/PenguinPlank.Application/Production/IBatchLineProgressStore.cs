using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Production;

/// <summary>
/// Reads a batch line for a stage change and persists the change the use case has already decided. The store
/// makes no business decision.
/// </summary>
public interface IBatchLineProgressStore
{
    /// <summary>Loads a line together with what the stage rules need from its batch.</summary>
    /// <param name="batchId">The batch the line must belong to.</param>
    /// <param name="lineId">The line identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The line, or <see langword="null"/> when no such line exists in that batch.</returns>
    Task<BatchLineForProgress?> GetLineAsync(Guid batchId, Guid lineId, CancellationToken cancellationToken);

    /// <summary>
    /// Moves a line to another stage and appends the history entry in one transaction, provided the stored row
    /// version still equals <paramref name="expectedRowVersion"/>.
    /// </summary>
    /// <param name="record">The decided stage change.</param>
    /// <param name="expectedRowVersion">The row version the caller read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new row version, or <see cref="ErrorCode.StaleVersion"/> when the line moved on.</returns>
    Task<Result<byte[]>> SaveStageChangeAsync(
        StageChangeRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    /// <summary>
    /// Marks the parent line as split and inserts its sublots in one transaction, provided the stored row
    /// version still equals <paramref name="expectedRowVersion"/>.
    /// </summary>
    /// <param name="record">The decided split.</param>
    /// <param name="expectedRowVersion">The row version of the parent line the caller read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new row versions, or <see cref="ErrorCode.StaleVersion"/> when the parent moved on.</returns>
    Task<Result<SavedSplit>> SaveSplitAsync(
        SplitRecord record,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

/// <summary>A batch line with the batch data the stage rules read.</summary>
public sealed record BatchLineForProgress
{
    /// <summary>The line identifier.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The planned quantity of the line.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The variant the line produces.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The stage the line is at, if any.</summary>
    public required Guid? CurrentStageId { get; init; }

    /// <summary>The line disposition.</summary>
    public required string? Disposition { get; init; }

    /// <summary>The instant before which the line must not leave its stage, if any.</summary>
    public required DateTimeOffset? WaitUntilUtc { get; init; }

    /// <summary>The row version the line was read at.</summary>
    public required byte[] RowVersion { get; init; }

    /// <summary>The serialized workflow snapshot of the line's batch, if the batch has one.</summary>
    public required string? WorkflowSnapshot { get; init; }
}

/// <summary>A decided move of a line to another stage, with its history entry.</summary>
public sealed record StageChangeRecord
{
    /// <summary>The line being moved.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The identifier of the new history entry.</summary>
    public required Guid HistoryId { get; init; }

    /// <summary>The stage the line leaves.</summary>
    public required Guid? PriorStageId { get; init; }

    /// <summary>The stage the line enters.</summary>
    public required Guid NewStageId { get; init; }

    /// <summary>The instant of the change.</summary>
    public required DateTimeOffset OccurredAtUtc { get; init; }

    /// <summary>The wait-until instant for the entered stage, or <see langword="null"/> when it has no wait.</summary>
    public required DateTimeOffset? WaitUntilUtc { get; init; }

    /// <summary>The acting user.</summary>
    public required Guid ActorUserId { get; init; }

    /// <summary>The history entry type, from <see cref="Domain.Production.StageHistoryEntryTypes"/>.</summary>
    public required string EntryType { get; init; }

    /// <summary>The optional note.</summary>
    public required string? Note { get; init; }

    /// <summary>The wait override or correction reason, if any.</summary>
    public required string? Reason { get; init; }
}

/// <summary>A decided split of a line into sublots.</summary>
public sealed record SplitRecord
{
    /// <summary>The line being split.</summary>
    public required Guid ParentLineId { get; init; }

    /// <summary>The batch of the parent line.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The variant of the parent line, shared by every sublot.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The stage the parent line is at, inherited by every sublot.</summary>
    public required Guid? CurrentStageId { get; init; }

    /// <summary>The wait-until instant of the parent line, inherited by every sublot.</summary>
    public required DateTimeOffset? WaitUntilUtc { get; init; }

    /// <summary>The instant of the split.</summary>
    public required DateTimeOffset OccurredAtUtc { get; init; }

    /// <summary>The sublots to create.</summary>
    public required IReadOnlyList<NewSublotRecord> Sublots { get; init; }
}

/// <summary>One decided sublot.</summary>
/// <param name="LineId">The new line identifier.</param>
/// <param name="Quantity">The positive whole quantity of the sublot.</param>
public sealed record NewSublotRecord(Guid LineId, int Quantity);

/// <summary>The row versions after a saved split.</summary>
/// <param name="ParentRowVersion">The new row version of the parent line.</param>
/// <param name="SublotRowVersions">The row version of each created sublot.</param>
public sealed record SavedSplit(byte[] ParentRowVersion, IReadOnlyDictionary<Guid, byte[]> SublotRowVersions);
