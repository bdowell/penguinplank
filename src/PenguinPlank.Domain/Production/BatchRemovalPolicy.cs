using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Production;

/// <summary>What is known about a batch when deciding whether it can be canceled or deleted.</summary>
/// <param name="Status">The batch status label.</param>
/// <param name="IsCompleted">Whether the batch has been completed, so its accepted output is already in stock.</param>
/// <param name="HasStageHistory">Whether any of its lines has moved between stages or had its stage corrected.</param>
/// <param name="HasSublots">Whether any line has been split into sublots.</param>
/// <param name="HasDispositionedLines">Whether any line is no longer simply in progress (completed, split or canceled).</param>
/// <param name="HasChildBatches">Whether another batch names this batch as its parent.</param>
public sealed record BatchRemovalFacts(
    string? Status,
    bool IsCompleted,
    bool HasStageHistory,
    bool HasSublots,
    bool HasDispositionedLines,
    bool HasChildBatches);

/// <summary>
/// Decides whether the Owner can cancel or permanently delete a production batch.
/// </summary>
/// <remarks>
/// <para>
/// A completed batch can be neither: its accepted output is already in stock, and removing the batch would leave stock
/// the ledger can no longer explain. Stock is corrected with a stock adjustment instead.
/// </para>
/// <para>
/// Canceling keeps the batch, its lines and their stage history, and records who canceled it and why. Deleting removes
/// the batch and its lines, so it is only allowed for a batch nothing has happened to yet: no stage moves, no splits,
/// no dispositions and no child batches. A batch with any progress is canceled instead.
/// </para>
/// </remarks>
public static class BatchRemovalPolicy
{
    /// <summary>The status of a canceled batch.</summary>
    public const string CanceledBatchStatus = "Canceled";

    /// <summary>The longest cancel reason accepted.</summary>
    public const int MaximumReasonLength = StageHistory.MaximumTextLength;

    /// <summary>Returns whether a batch status means the batch was canceled.</summary>
    /// <param name="status">The batch status.</param>
    /// <returns><see langword="true"/> for a canceled batch.</returns>
    public static bool IsCanceled(string? status) =>
        string.Equals(status, CanceledBatchStatus, StringComparison.Ordinal);

    /// <summary>Checks whether a batch can be canceled with the given reason.</summary>
    /// <param name="facts">The batch facts.</param>
    /// <param name="reason">The Owner's reason.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure explaining why not.</returns>
    public static Result ValidateCancel(BatchRemovalFacts facts, string? reason)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.IsCompleted)
        {
            return Invalid("A completed batch cannot be canceled, because its output is already in stock. Use a stock adjustment to correct stock.");
        }

        if (IsCanceled(facts.Status))
        {
            return Invalid("This batch is already canceled.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Invalid("A reason is required to cancel a batch.");
        }

        return reason.Trim().Length > MaximumReasonLength
            ? Invalid($"The reason cannot be longer than {MaximumReasonLength} characters.")
            : Result.Success();
    }

    /// <summary>Checks whether a batch can be permanently deleted.</summary>
    /// <param name="facts">The batch facts.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure explaining why not.</returns>
    public static Result ValidateDelete(BatchRemovalFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.IsCompleted)
        {
            return Invalid("A completed batch cannot be deleted, because its output is already in stock. Use a stock adjustment to correct stock.");
        }

        if (IsCanceled(facts.Status))
        {
            return Invalid("A canceled batch is kept with its history and cannot be deleted.");
        }

        if (facts.HasStageHistory || facts.HasSublots || facts.HasDispositionedLines || facts.HasChildBatches)
        {
            return Invalid("Work has already been recorded on this batch, so it cannot be deleted. Cancel it instead to keep its history.");
        }

        return Result.Success();
    }

    /// <summary>Returns whether a batch can be permanently deleted.</summary>
    /// <param name="facts">The batch facts.</param>
    /// <returns><see langword="true"/> when nothing has happened to the batch yet.</returns>
    public static bool CanDelete(BatchRemovalFacts facts) => ValidateDelete(facts).IsSuccess;

    private static Result Invalid(string message) => Result.Failure(ErrorCode.Validation, message);
}
