using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Production;

/// <summary>
/// Reads what a batch completion needs and persists the completion the use case has already decided. The store
/// makes no business decision.
/// </summary>
/// <remarks>
/// <see cref="SaveCompletionAsync"/> must run inside the transaction the use case owns, so the batch change, the
/// pieces, and the stock receipt commit or roll back together.
/// </remarks>
public interface IBatchCompletionStore
{
    /// <summary>Loads a batch with its lines and sublots.</summary>
    /// <param name="batchId">The batch identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The batch, or <see langword="null"/> when it does not exist.</returns>
    Task<BatchForCompletion?> GetBatchAsync(Guid batchId, CancellationToken cancellationToken);

    /// <summary>Loads what the completion needs to know about each variant.</summary>
    /// <param name="variantIds">The variant identifiers.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The facts of each variant that exists. An unknown variant has no entry.</returns>
    Task<IReadOnlyDictionary<Guid, VariantForCompletion>> GetVariantsAsync(
        IReadOnlyCollection<Guid> variantIds,
        CancellationToken cancellationToken);

    /// <summary>Finds the active Workshop Location where accepted output is received.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The Location identifier, or <see langword="null"/> when there is none.</returns>
    Task<Guid?> GetWorkshopLocationIdAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Writes the completion: the batch and line changes, the rework history entries, and the new pieces. Each
    /// changed row must still have the row version it was read at.
    /// </summary>
    /// <param name="record">The decided completion.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// Success, <see cref="ErrorCode.BatchAlreadyCompleted"/> when another completion won the race, or
    /// <see cref="ErrorCode.StaleVersion"/> when a line changed since it was read.
    /// </returns>
    Task<Result> SaveCompletionAsync(BatchCompletionRecord record, CancellationToken cancellationToken);

    /// <summary>Reads the recorded outcome of a completed batch.</summary>
    /// <param name="batchId">The batch identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The outcome, or <see langword="null"/> when the batch does not exist or is not completed.</returns>
    Task<BatchCompletionResult?> GetCompletionAsync(Guid batchId, CancellationToken cancellationToken);
}

/// <summary>A batch with the lines a completion reads.</summary>
public sealed record BatchForCompletion
{
    /// <summary>The batch identifier.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The batch status.</summary>
    public required string? Status { get; init; }

    /// <summary>The completion token. It is set once, by the first completion.</summary>
    public required Guid? IdempotencyCompletionToken { get; init; }

    /// <summary>The row version the batch was read at.</summary>
    public required byte[] RowVersion { get; init; }

    /// <summary>The serialized workflow snapshot, if the batch has one.</summary>
    public required string? WorkflowSnapshot { get; init; }

    /// <summary>Every line and sublot of the batch.</summary>
    public required IReadOnlyList<LineForCompletion> Lines { get; init; }
}

/// <summary>A line or sublot as a completion reads it.</summary>
public sealed record LineForCompletion
{
    /// <summary>The line identifier.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The variant produced.</summary>
    public required Guid VariantId { get; init; }

    /// <summary>The quantity of the line.</summary>
    public required int Quantity { get; init; }

    /// <summary>The stage the line is at.</summary>
    public required Guid? CurrentStageId { get; init; }

    /// <summary>The line disposition. A split line is a container.</summary>
    public required string? Disposition { get; init; }

    /// <summary>The row version the line was read at.</summary>
    public required byte[] RowVersion { get; init; }
}

/// <summary>The facts of a variant a completion needs.</summary>
/// <param name="VariantId">The variant identifier.</param>
/// <param name="IsActive">Whether the variant is active. An archived variant rejects new stock.</param>
/// <param name="TrackingMode">Whether output is tracked per piece or by quantity.</param>
/// <param name="CareProfileVersions">The versions of the variant's care profile, empty when it has none.</param>
public sealed record VariantForCompletion(
    Guid VariantId,
    bool IsActive,
    TrackingMode TrackingMode,
    IReadOnlyList<CareProfileVersion> CareProfileVersions);

/// <summary>A decided batch completion.</summary>
public sealed record BatchCompletionRecord
{
    /// <summary>The batch being completed.</summary>
    public required Guid BatchId { get; init; }

    /// <summary>The row version of the batch the decision was based on.</summary>
    public required byte[] BatchRowVersion { get; init; }

    /// <summary>The token that marks this completion. It is stored once on the batch.</summary>
    public required Guid CompletionToken { get; init; }

    /// <summary>The instant of the completion.</summary>
    public required DateTimeOffset CompletedAtUtc { get; init; }

    /// <summary>The acting user.</summary>
    public required Guid ActorUserId { get; init; }

    /// <summary>The dispositioned lines.</summary>
    public required IReadOnlyList<CompletedLineRecord> Lines { get; init; }

    /// <summary>The pieces to create, one per accepted unit of a serialized variant.</summary>
    public required IReadOnlyList<NewCompletionPieceRecord> Pieces { get; init; }
}

/// <summary>The decided disposition of one line.</summary>
public sealed record CompletedLineRecord
{
    /// <summary>The line identifier.</summary>
    public required Guid LineId { get; init; }

    /// <summary>The row version the line was read at.</summary>
    public required byte[] RowVersion { get; init; }

    /// <summary>The accepted quantity.</summary>
    public required int Accepted { get; init; }

    /// <summary>The rework quantity.</summary>
    public required int Rework { get; init; }

    /// <summary>The scrap quantity.</summary>
    public required int Scrap { get; init; }

    /// <summary>The scrap reason, when scrap is positive.</summary>
    public required string? ScrapReason { get; init; }

    /// <summary>The stage the line is at before completion.</summary>
    public required Guid? PriorStageId { get; init; }

    /// <summary>The rework return, or <see langword="null"/> when no units go back.</summary>
    public required ReworkReturnRecord? ReworkReturn { get; init; }
}

/// <summary>The return of rework units to a stage of the snapshot.</summary>
/// <param name="StageId">The stage the units return to.</param>
/// <param name="HistoryId">The identifier of the stage history entry.</param>
/// <param name="WaitUntilUtc">The wait-until instant of that stage, or <see langword="null"/> when it has no wait.</param>
public sealed record ReworkReturnRecord(Guid StageId, Guid HistoryId, DateTimeOffset? WaitUntilUtc);

/// <summary>One piece created by a completion.</summary>
/// <param name="PieceId">The new piece identifier.</param>
/// <param name="VariantId">The serialized variant.</param>
/// <param name="LineId">The batch line the piece came from.</param>
/// <param name="CareProfileVersionId">The care profile version in effect, or <see langword="null"/> when the variant has none.</param>
public sealed record NewCompletionPieceRecord(Guid PieceId, Guid VariantId, Guid LineId, Guid? CareProfileVersionId);
