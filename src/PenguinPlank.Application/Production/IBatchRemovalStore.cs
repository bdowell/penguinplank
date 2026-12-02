using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.Application.Production;

/// <summary>
/// The persistence boundary for canceling and deleting production batches. Every method runs inside the transaction
/// the caller opens, so the facts read and the change made are consistent.
/// </summary>
public interface IBatchRemovalStore
{
    /// <summary>
    /// Reads what is known about a batch and locks the batch and its lines until the surrounding transaction ends, so
    /// a concurrent stage move cannot slip in between the decision and the change.
    /// </summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The facts, or <see langword="null"/> when the batch does not exist.</returns>
    Task<BatchRemovalFacts?> LockAndReadFactsAsync(Guid batchId, CancellationToken cancellationToken);

    /// <summary>Marks the batch canceled and closes its lines that are still in progress.</summary>
    /// <param name="record">The cancellation to record.</param>
    /// <param name="expectedRowVersion">The batch version the Owner saw.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a <see cref="ErrorCode.StaleVersion"/> failure when the batch changed since it was read.</returns>
    Task<Result> CancelAsync(BatchCancellationRecord record, byte[] expectedRowVersion, CancellationToken cancellationToken);

    /// <summary>Removes the batch and its lines.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="expectedRowVersion">The batch version the Owner saw.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a <see cref="ErrorCode.StaleVersion"/> failure when the batch changed since it was read.</returns>
    Task<Result> DeleteAsync(Guid batchId, byte[] expectedRowVersion, CancellationToken cancellationToken);
}

/// <summary>A cancellation to write.</summary>
/// <param name="BatchId">The batch.</param>
/// <param name="Reason">The trimmed reason.</param>
/// <param name="CanceledByUserId">The Owner who canceled it.</param>
/// <param name="CanceledAtUtc">When it was canceled.</param>
public sealed record BatchCancellationRecord(Guid BatchId, string Reason, Guid CanceledByUserId, DateTimeOffset CanceledAtUtc);
