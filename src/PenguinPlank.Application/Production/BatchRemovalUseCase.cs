using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.Application.Production;

/// <summary>
/// Cancels or permanently deletes a production batch for the Owner. <see cref="BatchRemovalPolicy"/> decides what is
/// allowed; this use case checks the actor and the batch version, then reads the facts and makes the change in one
/// transaction while the batch's lines are locked.
/// </summary>
public sealed class BatchRemovalUseCase
{
    private readonly IBatchRemovalStore _store;
    private readonly ITransactionRunner _transactionRunner;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case.</summary>
    /// <param name="store">The removal store.</param>
    /// <param name="transactionRunner">Runs the read and the change in one transaction.</param>
    /// <param name="timeProvider">The clock for the cancellation time.</param>
    public BatchRemovalUseCase(IBatchRemovalStore store, ITransactionRunner transactionRunner, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _store = store;
        _transactionRunner = transactionRunner;
        _timeProvider = timeProvider;
    }

    /// <summary>Cancels a batch that is not completed, keeping its history.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="expectedVersion">The batch ETag the Owner saw.</param>
    /// <param name="reason">Why the batch is canceled; required.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a typed failure.</returns>
    public async Task<Result> CancelAsync(
        Guid batchId,
        string? expectedVersion,
        string? reason,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        Result<byte[]> precheck = Precheck(actor, expectedVersion, "cancel");
        if (precheck.IsFailure)
        {
            return Result.Failure(precheck.Error);
        }

        Result<bool> result = await _transactionRunner
            .RunAsync(
                async token =>
                {
                    BatchRemovalFacts? facts = await _store.LockAndReadFactsAsync(batchId, token).ConfigureAwait(false);
                    if (facts is null)
                    {
                        return NotFound();
                    }

                    Result allowed = BatchRemovalPolicy.ValidateCancel(facts, reason);
                    if (allowed.IsFailure)
                    {
                        return Result.Failure<bool>(allowed.Error);
                    }

                    // BatchRemovalPolicy.ValidateCancel rejected a blank reason.
                    var record = new BatchCancellationRecord(batchId, reason!.Trim(), actor.UserId, _timeProvider.GetUtcNow());
                    Result saved = await _store.CancelAsync(record, precheck.Value, token).ConfigureAwait(false);
                    return saved.IsSuccess ? Result.Success(true) : Result.Failure<bool>(saved.Error);
                },
                cancellationToken)
            .ConfigureAwait(false);
        return result.IsSuccess ? Result.Success() : Result.Failure(result.Error);
    }

    /// <summary>Permanently deletes a batch that nothing has happened to yet.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="expectedVersion">The batch ETag the Owner saw.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a typed failure.</returns>
    public async Task<Result> DeleteAsync(
        Guid batchId,
        string? expectedVersion,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        Result<byte[]> precheck = Precheck(actor, expectedVersion, "delete");
        if (precheck.IsFailure)
        {
            return Result.Failure(precheck.Error);
        }

        Result<bool> result = await _transactionRunner
            .RunAsync(
                async token =>
                {
                    BatchRemovalFacts? facts = await _store.LockAndReadFactsAsync(batchId, token).ConfigureAwait(false);
                    if (facts is null)
                    {
                        return NotFound();
                    }

                    Result allowed = BatchRemovalPolicy.ValidateDelete(facts);
                    if (allowed.IsFailure)
                    {
                        return Result.Failure<bool>(allowed.Error);
                    }

                    Result deleted = await _store.DeleteAsync(batchId, precheck.Value, token).ConfigureAwait(false);
                    return deleted.IsSuccess ? Result.Success(true) : Result.Failure<bool>(deleted.Error);
                },
                cancellationToken)
            .ConfigureAwait(false);
        return result.IsSuccess ? Result.Success() : Result.Failure(result.Error);
    }

    private static Result<byte[]> Precheck(ActorContext actor, string? expectedVersion, string action)
    {
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<byte[]>(ErrorCode.Forbidden, $"Only an Owner can {action} a production batch.");
        }

        return ETag.TryParse(expectedVersion, out byte[] rowVersion)
            ? Result.Success(rowVersion)
            : Result.Failure<byte[]>(
                ErrorCode.StaleVersion,
                "The batch was changed by someone else since you loaded it. Refresh to see the latest version.");
    }

    private static Result<bool> NotFound() => Result.Failure<bool>(ErrorCode.NotFound, "The production batch does not exist.");
}
